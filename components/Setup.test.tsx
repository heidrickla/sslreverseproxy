import React, { StrictMode } from 'react';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../services/apiClient';
import Setup from './Setup';

const CODE = 'AAAA-BBBB-CCCC-DDDD-EEEE';
const mocks = vi.hoisted(() => ({
  state: vi.fn(), address: vi.fn(), passkey: vi.fn(), administrator: vi.fn(), createPasskey: vi.fn(), finishSetup: vi.fn(),
}));

vi.mock('../contexts/AuthContext', () => ({ useAuth: () => ({ finishSetup: mocks.finishSetup }) }));
vi.mock('../utils/webauthn', async (importOriginal) => {
  const real = await importOriginal<typeof import('../utils/webauthn')>();
  return { ...real, passkeysSupported: () => true, createPasskey: mocks.createPasskey };
});
vi.mock('../services/apiClient', async (importOriginal) => {
  const real = await importOriginal<typeof import('../services/apiClient')>();
  return { ...real, api: { ...real.api, setup: mocks } };
});

const state = (over = {}) => ({ origin: null, fixed: false, certificateReady: true, certificateError: null, ...over });
const open = (hash = `#setup=${CODE}`) => {
  window.history.replaceState(null, '', `/${hash}`);
  render(<StrictMode><Setup /></StrictMode>);
};

beforeEach(() => { mocks.state.mockResolvedValue(state()); });
afterEach(() => { cleanup(); vi.resetAllMocks(); });

describe('Setup', () => {
  it('takes the code from the link and leaves none of it in the address bar', async () => {
    open();
    await screen.findByLabelText('Domain');
    expect(mocks.state).toHaveBeenCalledWith(CODE);
    expect(window.location.href).not.toContain(CODE);
  });

  it('asks for a code without a link, and again when the code is refused', async () => {
    mocks.state.mockRejectedValue(new ApiError(403, 'This setup code is wrong or has expired.'));
    open('');
    fireEvent.change(screen.getByLabelText('Setup code'), { target: { value: ' nope ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Continue' }));
    expect((await screen.findByRole('alert')).textContent).toContain('wrong or has expired');
    expect(mocks.state).toHaveBeenCalledWith('nope');
    expect(screen.getByLabelText('Setup code')).toBeTruthy();
  });

  it('sends the domain and links to it, with the code, once its certificate is there', async () => {
    mocks.address.mockResolvedValue(state({ origin: 'https://proxy.example.com' }));
    open();
    fireEvent.change(await screen.findByLabelText('Domain'), { target: { value: 'proxy.example.com' } });
    fireEvent.click(screen.getByRole('button', { name: 'Use this domain' }));
    const link = await screen.findByRole('link', { name: 'Continue at proxy.example.com' });
    expect(link.getAttribute('href')).toBe(`https://proxy.example.com/#setup=${CODE}`);
    expect(mocks.address).toHaveBeenCalledWith(CODE, 'proxy.example.com', null);
    expect(screen.queryByLabelText('Your name')).toBeNull();
  });

  it('shows why the certificate is not there yet, and lets the domain be corrected', async () => {
    mocks.state.mockResolvedValue(state({ origin: 'https://typo.example.com', certificateReady: false, certificateError: 'NXDOMAIN' }));
    open();
    expect(await screen.findByText(/NXDOMAIN/)).toBeTruthy();
    expect(screen.queryByRole('link')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Use another address' }));
    expect(screen.getByLabelText('Domain')).toBeTruthy();
  });

  it('does not offer to change an address the installation sets', async () => {
    mocks.state.mockResolvedValue(state({ origin: 'https://proxy.example.com', fixed: true }));
    open();
    await screen.findByRole('link');
    expect(screen.queryByRole('button', { name: 'Use another address' })).toBeNull();
  });

  it('creates the administrator at the right address and shows the recovery key before it goes on', async () => {
    const signIn = { csrfToken: 't', expiresAt: '', user: {} };
    mocks.state.mockResolvedValue(state({ origin: window.location.origin }));
    mocks.passkey.mockResolvedValue({ handle: 'h', options: { o: 1 } });
    mocks.createPasskey.mockResolvedValue({ id: 'x' });
    mocks.administrator.mockResolvedValue({ signIn, recoveryKey: 'srp.recovery' });
    open();
    fireEvent.change(await screen.findByLabelText('Your name'), { target: { value: 'Pat' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create administrator and passkey' }));
    expect((await screen.findByLabelText('Recovery key') as HTMLInputElement).value).toBe('srp.recovery');
    expect(mocks.passkey).toHaveBeenCalledWith(CODE, 'Pat');
    expect(mocks.administrator).toHaveBeenCalledWith(CODE, 'h', { id: 'x' });
    expect(mocks.finishSetup).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'I have saved it' }));
    await waitFor(() => expect(mocks.finishSetup).toHaveBeenCalledWith(signIn));
  });
});
