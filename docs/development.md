# Development

How to build, test and change SSLReverseProxy. Usage is in the [README](../README.md); the control plane's configuration and endpoints are in [server/README.md](../server/README.md).

## Layout

| Path | Contents |
| --- | --- |
| `/` (React, TypeScript, Vite) | Admin UI: dashboard, proxy control, servers and rules, SSL certificates, users, API keys, audit log, settings. Talks to the API through [`services/apiClient.ts`](../services/apiClient.ts). |
| [`server/`](../server/README.md) (ASP.NET Core, .NET 10) | Control plane: authentication, authorization, secret custody, proxy lifecycle. Endpoint and configuration reference in its README. |
| `e2e/` | Playwright browser tests and the screenshot script |

## Try it on demo data

With the .NET 10 SDK and Bun 1.4, from a clone (example domains and documentation IP addresses):

```bash
bun install
Seed__Demo=true ConnectionStrings__AppDb="Data Source=/tmp/sslrp-demo.db" dotnet run --project server/src/SslReverseProxy.Api &
bun run dev
```

Open http://localhost:5173. The UI claims the one-time bootstrap key from the local control plane and signs in as Bootstrap Admin; the dashboard shows 1 active server, 1 inactive server and 1 server error. Traffic figures need Caddy running; `bun run e2e` and `bun run screenshots` start it on unprivileged ports.

| Symptom | Fix |
|---|---|
| The UI asks for an API key instead of signing in | The bootstrap key is claimed once per seeding process, and demo data seeds only a new database. Stop the control plane, delete `/tmp/sslrp-demo.db`, and run the `dotnet run` line again. |
| `dotnet run` fails with `address already in use` on 5195 | Another process holds the port. Stop it, or run the control plane elsewhere and point the dev UI at it with `SSLRP_API_TARGET`. |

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

`bun run e2e` starts the control plane with demo data on a new database, builds the UI, serves it from the control plane, and checks every view in both themes, server statuses and live status updates. With `SSLRP_TEST_CADDY` naming a Caddy built with the plugins, it also starts the proxy, checks plaintext and TLS hosts and a stripped path route on its HTTP port, checks the dashboard shows the traffic it served, reads certificates from Caddy and renews a wildcard through the UI. A local listener checks the Settings test alert, and a virtual authenticator registers a passkey and signs in with it. A second control plane, in Production on a new database, goes through setup from its link.

The specs share that control plane, so `playwright.config.ts` groups them: the ones that need the servers as seeded run first, then the ones that add servers or compare configs, one at a time. A spec in neither group must leave the servers and the proxy alone.

| Needs | Detail |
| --- | --- |
| Browser | `bunx playwright install chromium`, once |
| Free ports | 5195 and 4173 (API and UI), 5196 (setup), 8790 (alert listener); with Caddy also 8780, 8743, 2019 and 8791 (sign-in stub) |
| Caddy | issues from its own CA, with config and data under the run's temp directory |

## CI

`.github/workflows/ci.yml` runs on push, pull request and a daily schedule, on the forge and GitHub.

| Job | Runs |
| --- | --- |
| Backend (.NET) | restore, Release build, `dotnet test` with Caddy required, the NuGet advisory check (high and critical fail) |
| Frontend (React) | frozen install, `tsc`, Vitest, build, `bun audit --audit-level=high`, a check for committed private keys and env files |
| Browser smoke test | `bun run e2e` with Caddy |
| Container image | builds `server/Dockerfile`, then `.github/scripts/check_image.sh`: Caddy modules, hybrid TLS, unprivileged user, healthcheck, pages and setup link; checks `install.sh` with ShellCheck |
| Dependency CVEs (npm, high+, self-fixing) | scheduled and manual runs only: applies `bun audit fix` when it clears the audit and the frontend gates, and commits the lock file |

The backend and browser jobs keep what they compiled, keyed on `server/` and the SDK version, so a change that touches neither compiles nothing. The tests and the advisory checks run every time, and a pull request's build is never kept.

## Release

1. Set the version in `package.json`, and give the CHANGELOG a section for it.
2. Push the tag, such as `v1.2.3`, to GitHub. `.github/workflows/release.yml` builds the image on an amd64 and an arm64 runner, checks each with `check_image.sh`, and publishes `ghcr.io/heidrickla/sslreverseproxy:1.2.3` and, unless the tag is a prerelease, `:latest`.
3. Check that a computer without a GitHub login can pull it: `docker logout ghcr.io && docker pull ghcr.io/heidrickla/sslreverseproxy:latest`. If it is denied, make the package public under its Package settings on GitHub, in Danger Zone.
4. Publish the GitHub release with the CHANGELOG section as its notes. It carries no files.

`install.sh` downloads `:latest` when it is run outside a clone, and builds inside one.

## Changes

- A dependency advisory is fixed by upgrading or pinning the patched release, never by an ignore entry.
- A fix comes with a test that fails without it.
- Screenshots come from the demo data only: example domains, documentation IP addresses, no keys.
- Commit messages follow Conventional Commits (`type(scope): description`).
