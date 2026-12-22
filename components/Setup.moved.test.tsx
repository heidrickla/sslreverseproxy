// @vitest-environment-options { "url": "https://first.example.com/" }
import React from 'react';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import Setup from './Setup';

const mocks = vi.hoisted(() => ({ state: vi.fn(), address: vi.fn() }));
vi.mock('../contexts/AuthContext', () => ({ useAuth: () => ({ finishSetup: vi.fn() }) }));
vi.mock('../utils/webauthn', async (importOriginal) => {
  const real = await importOriginal<typeof import('../utils/webauthn')>();
  return { ...real, passkeysSupported: () => true };
});
vi.mock('../services/apiClient', async (importOriginal) => {
  const real = await importOriginal<typeof import('../services/apiClient')>();
  return { ...real, api: { ...real.api, setup: mocks } };
});
afterEach(cleanup);

it('links to the new domain at once when it replaces the one the page is open at', async () => {
  const at = (origin: string, certificateReady: boolean) => ({ origin, fixed: false, certificateReady, certificateError: null });
  mocks.state.mockResolvedValue(at('https://first.example.com', true));
  mocks.address.mockResolvedValue(at('https://second.example.com', false));
  window.history.replaceState(null, '', '/#setup=CODE');
  render(<Setup />);
  fireEvent.click(await screen.findByRole('button', { name: 'Use another address' }));
  fireEvent.change(screen.getByLabelText('Domain'), { target: { value: 'second.example.com' } });
  fireEvent.click(screen.getByRole('button', { name: 'Use this domain' }));
  const link = await screen.findByRole('link', { name: 'Continue at second.example.com' });
  expect(link.getAttribute('href')).toBe('https://second.example.com/#setup=CODE');
});
