# Development

How to build, test and change SSLReverseProxy. Usage is in the [README](../README.md); the control plane's configuration and endpoints are in [server/README.md](../server/README.md).

## Frontend

Bun 1.4, and Node.js 22.12 or later for Vitest. Packages install from `bun.lock`.

| Command | Does |
| --- | --- |
| `bun install` | Installs from `bun.lock`. |
| `bun run dev` | Dev server. `/api` is forwarded to `http://localhost:5195`; `SSLRP_API_TARGET` changes the target. |
| `bun run build && bun run preview` | Production build with the injected Content-Security-Policy, same `/api` forwarding. |
| `bunx tsc --noEmit` | Type check. |
| `bun run test` | Vitest suite. |
| `bun run e2e` | Playwright tests (below). |
| `bun run screenshots` | Retakes `docs/screenshots` from the demo data (dark theme, 1440 x 1000), with proxy traffic when `SSLRP_TEST_CADDY` is set. |

## Control plane

.NET 10 SDK, from `server/`:

| Command | Does |
| --- | --- |
| `dotnet test` | Unit and integration tests. |
| `SSLRP_TEST_CADDY=<caddy> SSLRP_REQUIRE_CADDY=1 dotnet test` | Also runs the generated config permutations through `caddy validate`, failing instead of skipping without the plugins. |
| `dotnet run --project src/SslReverseProxy.Api` | Runs the API on port 5195 in Development. `Seed__Demo=true` fills a new database with demo data. |

The Caddy build with the rate-limit and Cloudflare plugins is in [server/README.md](../server/README.md#caddy).

## Browser tests

`bun run e2e` starts the control plane with demo data on a new database, builds and previews the UI, and checks every view in both themes, server statuses and live status updates. With `SSLRP_TEST_CADDY` naming a Caddy built with the plugins, it also starts the proxy, checks plaintext and TLS hosts and a stripped path route on its HTTP port, checks the dashboard shows the traffic it served, reads certificates from Caddy and renews a wildcard through the UI. A local listener checks the Settings test alert, and a virtual authenticator registers a passkey and signs in with it.

| Needs | Detail |
| --- | --- |
| Browser | `bunx playwright install chromium`, once |
| Free ports | 5195 (API), 4173 (preview), 8790 (alert listener); with Caddy also 8780, 8743, 2019 and 8791 (sign-in stub) |
| Caddy | issues from its own CA, with config and data under the run's temp directory |

## CI

`.github/workflows/ci.yml` runs on push, pull request and a daily schedule, on the forge and GitHub.

| Job | Runs |
| --- | --- |
| Backend (.NET) | restore, Release build, `dotnet test` with Caddy required, the NuGet advisory check (high and critical fail) |
| Frontend (React) | frozen install, `tsc`, Vitest, build, `bun audit --audit-level=high`, a check for committed private keys and env files |
| Browser smoke test | `bun run e2e` with Caddy |
| Container image | builds `server/Dockerfile`, checks the Caddy modules and the healthcheck |
| Dependency CVEs (npm, high+, self-fixing) | scheduled and manual runs only: applies `bun audit fix` when it clears the audit and the frontend gates, and commits the lock file |

## Changes

- A dependency advisory is fixed by upgrading or pinning the patched release, never by an ignore entry.
- A fix comes with a test that fails without it.
- Screenshots come from the demo data only: example domains, documentation IP addresses, no keys.
- Commit messages follow Conventional Commits (`type(scope): description`).
