# SSLReverseProxy

A control plane for a [Caddy](https://caddyserver.com) reverse proxy: a React admin UI over an ASP.NET Core (.NET 10) service that runs Caddy and manages its servers, routes, certificates, access and audit trail.

![Dashboard](docs/screenshots/dashboard.png)

## Install

On a Linux computer with Docker or Podman, and with ports 80 and 443 free:

```bash
curl -fsSLO https://raw.githubusercontent.com/heidrickla/sslreverseproxy/main/install.sh && chmod +x install.sh && sudo ./install.sh
```

The script asks for a domain name (optional), shows what it will do, downloads the app, starts it, and prints a link. The link opens a page that creates the administrator with a passkey; it works once, for one hour. Leave out `sudo` when your user may run Docker.

Keep the script, and run it the same way each time:

| To | Run |
|---|---|
| Get a new link | `sudo ./install.sh link` |
| Change the domain, email or ports | `sudo ./install.sh` |
| Upgrade; keys, certificates and settings stay | `sudo ./install.sh upgrade` |
| Remove the app and keep its data | `sudo ./install.sh uninstall` |
| Remove everything | `sudo ./install.sh uninstall --delete-data` |

Unattended installation, installing without the script, and every setting: [docs/install.md](docs/install.md). An installation made with the compose file is taken over by the same command; read [From an older installation](docs/install.md#from-an-older-installation) first.

## Publish your first site

To serve an app at `192.0.2.20:3000` as `https://wiki.example.com`, point that name's DNS record at the computer that runs SSLReverseProxy. Then, in the console:

1. Under Servers, choose Add server and give it a name and the address `192.0.2.20`.
2. Open the server and choose Add proxy rule, with the domain `wiki.example.com` and the upstream address `http://192.0.2.20:3000`.
3. Under Proxy, choose Start, or Reload when it is running already. Reload shows what will change first.

Caddy gets the certificate and renews it. The SSL page shows its state.

## Requirements

| Item | Needs |
|---|---|
| System | 64-bit Linux on Intel, AMD or ARM, with Docker or Podman |
| Disk | 2 GB free |
| Certificates | A domain name, with ports 80 and 443 reachable from the internet, or a Cloudflare API token for DNS validation |
| Browser | One that supports passkeys |

## Features

| Area | What it does |
|---|---|
| Proxy | Starts, stops, validates and reloads Caddy; shows a redacted diff against Caddy's running config before a reload or rollback, and refuses the push if either side moved since |
| Routes | Servers with host and path routes (optional path strip), per-route IP allow and deny lists, rate limits and Basic auth |
| Sign-in on a route | Authelia, Authentik or oauth2-proxy forward auth, or a Cloudflare Access token check |
| Certificates | ACME through Caddy, the certificate Caddy serves for each name, forced renewals, wildcards over Cloudflare DNS-01 with a server-held token |
| Encryption | TLS 1.3 with post-quantum hybrid key exchange, to browsers and to `https://` upstreams that support it |
| Server status | Background probe of every enabled rule's upstreams; live updates in the UI |
| Traffic | Requests, bandwidth, status classes, response time and percentiles from Caddy's metrics over 24 hours; each rule's recent requests without query strings or headers |
| Alerts | Server and certificate events to a webhook (such as Home Assistant's) or ntfy, with a test button |
| First run | A one-time link creates the administrator with a passkey and gives the console its domain and certificate |
| Authentication | Passkeys (cookie sessions with CSRF tokens), hashed API keys scoped to chosen permissions and expiring within a year, or mutual TLS |
| Authorization | Deny-by-default roles (Admin, Editor, Viewer) on every action; every upstream re-validated server-side against SSRF |
| Backup | Exports servers, rules and certificate definitions to a file; imports one, merge or replace, after a dry run of the exact changes |
| Audit | Append-only audit trail with config snapshots and one-call rollback |
| UI | Light and dark themes, custom themes, interface scale |
| Home Assistant | The [ha-sslreverseproxy](https://github.com/heidrickla/ha-sslreverseproxy) integration, with a preset for its API key |

## Screenshots

Taken with demo data.

| Proxy control | Reload preview |
| --- | --- |
| ![Proxy control](docs/screenshots/proxy-control.png) | ![Reload preview](docs/screenshots/reload-preview.png) |

| Servers | Proxy rules |
| --- | --- |
| ![Servers](docs/screenshots/servers.png) | ![Proxy rules](docs/screenshots/proxy-rules.png) |

| Recent requests to a rule | Sign-in on a rule |
| --- | --- |
| ![Recent requests to a rule](docs/screenshots/recent-requests.png) | ![Sign-in on a rule](docs/screenshots/rule-sign-in.png) |

| API keys | New API key |
| --- | --- |
| ![API keys](docs/screenshots/api-keys.png) | ![New API key](docs/screenshots/api-key-new.png) |

| SSL certificates | Users |
| --- | --- |
| ![SSL certificates](docs/screenshots/certificates.png) | ![Users](docs/screenshots/users.png) |

| Backup | Audit log |
| --- | --- |
| ![Backup](docs/screenshots/backup.png) | ![Audit log](docs/screenshots/audit-log.png) |

## Troubleshooting

| Symptom | Fix |
|---|---|
| The installer says a port is in use | It names the program that holds it. Stop that program, or give another port, such as `sudo ./install.sh --http-port 8000`. |
| The setup page waits for the certificate | It shows the last error. The domain's DNS record has to point at this computer, and ports 80 and 443 have to be reachable from the internet. |
| A rule is refused with `Loopback upstreams are not allowed by policy` | The app runs in a container, where `localhost` is the container itself. Give this computer's network address instead. |
| The setup link is lost or too old | `sudo ./install.sh link` |
| The passkey is lost, or the domain changed | Sign in with the recovery key that setup showed, then add a passkey under Settings. A passkey works only at the address it was made at. |
| Safari does not stay signed in at `http://localhost` | Safari keeps no secure cookie there. Use another browser, or give the console a domain. |
| The log says `Security:ApiKeyPepper is not set` | The database is from before the app kept its own pepper. Set `Security__ApiKeyPepper` to the value used then ([docs/install.md](docs/install.md#from-an-older-installation)). |

## Documentation

| Document | Contents |
|---|---|
| [docs/install.md](docs/install.md) | Unattended and manual installation, settings, data, upgrading an older installation |
| [server/README.md](server/README.md) | Architecture, configuration, endpoints, Caddy build |
| [SECURITY.md](SECURITY.md) | Security model and trust boundaries |
| [docs/development.md](docs/development.md) | Contribution guide: layout, build, tests, screenshots, CI, releases |
| [CHANGELOG.md](CHANGELOG.md) | What changed |
| [LICENSE](LICENSE) | MIT |
