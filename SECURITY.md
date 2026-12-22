# Security model

The React SPA reads and writes everything through the control plane in [`server/`](server/README.md), via [`services/apiClient.ts`](services/apiClient.ts). Anything in the browser is under the user's control, so the client is never a security boundary.

## Client

| Measure | Detail |
| --- | --- |
| No secrets in the bundle | Nothing is injected through Vite `define`, which substitutes text literally into the public JS. |
| No third-party scripts | React, charts and Tailwind are bundled from npm. A production Content-Security-Policy is injected at build time (`vite.config.ts`, `config/csp.ts`). |
| Input checks | Proxy targets are restricted to `http(s)` URLs and reject cloud-metadata and link-local hosts; domains and server IPs are format-checked (`utils/validation.ts`). These advise; the server decides. |
| Permission gating | The UI hides actions outside the effective permissions `/api/whoami` reports, as a usability aid. |
| Credentials in the browser | An API key is held in sessionStorage and sent without cookies. A passkey session is an HttpOnly cookie script cannot read; its CSRF token is held in memory and recovered from `/api/auth/session` after a reload. |
| Theme CSS | Only `--color-*` keys with `#hex` values from stored themes are applied (`contexts/ThemeContext.tsx`). |
| Uploads | Avatars and logos reject SVG and oversized files and are re-encoded through a canvas (`utils/imageFile.ts`). |

## Server

| Concern | Control |
| --- | --- |
| Authentication | API keys (`X-Api-Key` or Bearer) stored as PBKDF2-SHA256 hashes with a per-key salt and a server pepper, verified in constant time, revocable, expiring within 365 days, limited to chosen permissions. Passkeys (WebAuthn, user verification required) start cookie sessions stored as SHA-256 hashes, rechecked on every request, with an Origin check and a CSRF token on unsafe methods. Optional mutual TLS pinned to client-certificate thumbprints. |
| First administrator | Only `install.sh link`, run on the host, makes a setup code: 100 random bits, valid for an hour, replaced by the next one, kept as a SHA-256 hash and compared in constant time. Without one, or once any user exists, every setup request is refused, so an installation from before setup existed cannot be claimed. Requests are limited to 30 a minute per client IP, wrong codes are audited, and the claim that wins spends the code in the transaction that creates the administrator. The code travels in the link's fragment, which browsers do not send, and the page removes it from the address bar. |
| Console address | Caddy serves the console on its own host, ahead of every rule. No rule may use that host, with any path, since a page there would act as the signed-in administrator. |
| Authorization | Deny-by-default policies map roles to permissions on every endpoint (`server/src/SslReverseProxy.Core/Security/Permissions.cs`). A key's scopes intersect its owner's current role on every request; a key issues only keys within its own permissions, and a scoped key cannot add passkeys. |
| Secret custody | Certificates are issued and renewed by Caddy (ACME). The app makes the API-key pepper on its first start and keeps it beside the database, readable by its user alone; it is never replaced. The Cloudflare token, alert target URLs and tokens, and TLS material come from configuration, user-secrets or the environment, never source, and the API never returns them. The browser stores none of them. |
| SSRF | `ProxyTargetValidator` re-validates every upstream and sign-in verifier before config reaches the proxy: `http(s)` only, cloud-metadata and link-local blocked, private and loopback gated by policy, applied to every address a host name resolves to; `localhost` and `*.localhost` are loopback. Health probes check each address again at connect time, dial only those, and follow no redirects. |
| Key exchange | Post-quantum hybrid `X25519MLKEM768` over TLS 1.3 with every peer that supports it: Caddy to clients and `https://` upstreams, and in the container image the API's own connections (health checks, alerts, Cloudflare Access). Run outside the image, the API needs OpenSSL 3.5 or later on Linux. Certificates still use classical signatures. |
| Headers | `SecurityHeadersMiddleware` sends hardening headers on every response, with a JSON-only CSP for the API and a framing ban for the pages, which carry their own policy; HSTS and HTTPS redirect in Production. |
