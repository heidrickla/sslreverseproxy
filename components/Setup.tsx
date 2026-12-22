import React, { useCallback, useEffect, useState } from 'react';
import LogoIcon from './icons/LogoIcon';
import Button from './Button';
import { useAuth } from '../contexts/AuthContext';
import { api, ApiError, apiErrorMessage, SetupDone, SetupState } from '../services/apiClient';
import { createPasskey, isCancelled, passkeysSupported } from '../utils/webauthn';

const FRAGMENT = '#setup=';
// The server allows 30 setup requests a minute.
const POLL_MS = 5000;

const codeFromLink = (): string =>
  window.location.hash.startsWith(FRAGMENT) ? window.location.hash.slice(FRAGMENT.length) : '';

const message = (e: unknown): string => {
  if (e instanceof ApiError && e.status === 429) return 'Too many attempts. Wait a minute, then try again.';
  const detail = e instanceof ApiError ? (e.problem as { detail?: string } | undefined)?.detail : undefined;
  return detail ?? apiErrorMessage(e, 'The server could not be reached. Try again.');
};

/** First run: the setup link's code, the console's address, then the administrator and a passkey. */
const Setup: React.FC = () => {
  const { finishSetup } = useAuth();
  const [code, setCode] = useState(codeFromLink);
  const [state, setState] = useState<SetupState | null>(null);
  const [changing, setChanging] = useState(false);
  const [done, setDone] = useState<SetupDone | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(!!code);
  const [copied, setCopied] = useState(false);

  // A refused code sends the person back to the first step; any other error stays on the step it happened in.
  const attempt = useCallback(async (work: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (e) {
      if (e instanceof ApiError && e.status === 403) setState(null);
      if (!isCancelled(e)) setError(message(e));
    } finally {
      setBusy(false);
    }
  }, []);

  const open = useCallback((withCode: string) => attempt(async () => setState(await api.setup.state(withCode))), [attempt]);

  // The link's code leaves the address bar and the history at once. Opening another link in this tab changes only
  // the fragment, which loads nothing.
  useEffect(() => {
    const take = () => {
      const fromLink = codeFromLink();
      if (!fromLink) return;
      window.history.replaceState(null, '', window.location.pathname);
      setCode(fromLink);
      void open(fromLink);
    };
    take();
    window.addEventListener('hashchange', take);
    return () => window.removeEventListener('hashchange', take);
  }, [open]);

  const here = state?.origin === window.location.origin;
  // At another domain, this page's own address was just replaced and answers no more, so there is nothing to poll.
  const replaced = !here && window.location.protocol === 'https:';
  const waiting = !!state?.origin && !here && !replaced && !state.certificateReady && !changing && !done;
  useEffect(() => {
    if (!waiting) return;
    const timer = setInterval(() => {
      api.setup.state(code).then(setState, (e: unknown) => {
        if (e instanceof ApiError && e.status === 403) setState(null);
        setError(message(e));
      });
    }, POLL_MS);
    return () => clearInterval(timer);
  }, [waiting, code]);

  const submit = (work: (form: FormData) => Promise<void>) => (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const form = new FormData(e.currentTarget);
    void attempt(() => work(form));
  };
  const useAddress = async (domain: string | null, email: string | null) => {
    setState(await api.setup.address(code, domain, email));
    setChanging(false);
  };

  const changeAddress = state && !state.fixed && (
    <button type="button" className="mt-4 text-sm text-on-surface-muted underline" onClick={() => { setError(null); setChanging(true); }}>
      Use another address
    </button>
  );

  const step = () => {
    if (done) {
      const copy = () => navigator.clipboard.writeText(done.recoveryKey).then(() => setCopied(true), () => setCopied(false));
      return (
        <div className="space-y-4">
          <p className="text-sm text-on-surface-muted">
            Your passkey is ready. Keep this recovery key somewhere safe: it signs you in if you lose the passkey or
            change the address. It is not shown again.
          </p>
          <input readOnly aria-label="Recovery key" value={done.recoveryKey} onFocus={e => e.target.select()} className="field font-mono text-xs" />
          <div className="flex justify-end gap-2">
            <Button type="button" variant="secondary" onClick={copy}>{copied ? 'Copied' : 'Copy'}</Button>
            <Button type="button" onClick={() => finishSetup(done.signIn)}>I have saved it</Button>
          </div>
        </div>
      );
    }
    if (!state) {
      return (
        <form key="code" className="space-y-4" onSubmit={submit(async form => {
          const typed = String(form.get('code')).trim();
          setCode(typed);
          setState(await api.setup.state(typed));
        })}>
          <p className="text-sm text-on-surface-muted">
            Open the setup link the installer printed, or enter its code. For a new one, run this on the server:{' '}
            <code className="font-mono">./install.sh link</code>
          </p>
          <div>
            <label htmlFor="setup-code" className="field-label">Setup code</label>
            <input id="setup-code" name="code" required autoComplete="off" spellCheck={false} className="field font-mono" placeholder="XXXX-XXXX-XXXX-XXXX-XXXX" />
          </div>
          <Button type="submit" className="w-full" disabled={busy}>Continue</Button>
        </form>
      );
    }
    if (!state.origin || changing) {
      return (
        <form key="address" className="space-y-4" onSubmit={submit(form =>
          useAddress(String(form.get('domain')).trim(), String(form.get('email')).trim() || null))}>
          <p className="text-sm text-on-surface-muted">
            Give this console a domain name whose DNS record points at this server, with ports 80 and 443 reachable from
            the internet. It gets a certificate by itself.
          </p>
          <div>
            <label htmlFor="setup-domain" className="field-label">Domain</label>
            <input id="setup-domain" name="domain" required autoCapitalize="none" spellCheck={false} className="field" placeholder="proxy.example.com" />
          </div>
          <div>
            <label htmlFor="setup-email" className="field-label">Email for certificate notices (optional)</label>
            <input id="setup-email" name="email" type="email" autoComplete="email" className="field" />
          </div>
          <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Applying…' : 'Use this domain'}</Button>
          {window.location.hostname === 'localhost' && (
            <Button type="button" variant="secondary" className="w-full" disabled={busy}
              onClick={() => attempt(() => useAddress(null, null))}>
              Use it only on this computer
            </Button>
          )}
        </form>
      );
    }
    if (!here) {
      return (
        <div>
          {state.certificateReady || replaced ? (
            <>
              <p className="text-sm text-on-surface-muted mb-4">
                {replaced
                  ? 'The console has moved. Continue at its new address; its certificate can take a minute to arrive.'
                  : 'The console is ready at its own address. Continue there, since a passkey belongs to the address it is made at.'}
              </p>
              <a className="block w-full rounded-lg bg-primary px-4 py-2 text-center text-sm font-medium text-white hover:brightness-110" href={`${state.origin}/${FRAGMENT}${code}`}>
                Continue at {new URL(state.origin).host}
              </a>
            </>
          ) : (
            <>
              <p role="status" className="text-sm text-on-surface-muted">
                Getting a certificate for {new URL(state.origin).host}. This page checks every few seconds.
              </p>
              {state.certificateError && (
                <p className="mt-4 text-sm text-warning break-words">The last attempt failed and is retried: {state.certificateError}</p>
              )}
            </>
          )}
          {!replaced && changeAddress}
          {state.fixed && !state.certificateReady && (
            <p className="mt-4 text-sm text-on-surface-muted">
              The installer set this domain. To change it, run this on the server:{' '}
              <code className="font-mono">./install.sh --domain name.example.com</code>
            </p>
          )}
        </div>
      );
    }
    if (!passkeysSupported()) return <p className="text-sm text-warning">This browser cannot create passkeys. Open the setup link in another one.</p>;
    return (
      <div>
        <form key="administrator" className="space-y-4" onSubmit={submit(async form => {
          const { handle, options } = await api.setup.passkey(code, String(form.get('name')));
          setDone(await api.setup.administrator(code, handle, await createPasskey(options)));
        })}>
          <p className="text-sm text-on-surface-muted">
            Create the administrator. You sign in with a passkey, held by this device or your password manager, at {window.location.host}.
          </p>
          <div>
            <label htmlFor="setup-name" className="field-label">Your name</label>
            <input id="setup-name" name="name" required maxLength={100} autoComplete="name" className="field" />
          </div>
          <Button type="submit" className="w-full" disabled={busy}>{busy ? 'Creating…' : 'Create administrator and passkey'}</Button>
        </form>
        {changeAddress}
      </div>
    );
  };

  return (
    <div className="min-h-screen bg-background flex flex-col justify-center items-center p-4">
      <div className="w-full max-w-md">
        <div className="flex justify-center mb-6">
          <span className="icon-chip w-14 h-14 rounded-2xl"><LogoIcon className="w-8 h-8" /></span>
        </div>
        <div className="card shadow-2xl shadow-black/30 p-8">
          <h1 className="text-2xl font-semibold tracking-tight text-center text-on-surface mb-6">Set up SSL Reverse Proxy</h1>
          {step()}
          {error && <p role="alert" className="mt-4 text-sm text-danger break-words">{error}</p>}
        </div>
      </div>
    </div>
  );
};

export default Setup;
