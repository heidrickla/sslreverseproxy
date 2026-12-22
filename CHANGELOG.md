# Changelog

## 0.1.0 - 2026-12-22

The first numbered release of SSLReverseProxy, a web console that runs a [Caddy](https://caddyserver.com) reverse proxy and manages its routes, certificates, access and audit trail. The container image is `ghcr.io/heidrickla/sslreverseproxy:0.1.0`, for amd64 and arm64, and `install.sh` installs it.

### If you already run it

Upgrade: earlier builds let a client fake the address it is seen under (see Security below). On the computer that runs it, with the old container still there:

```bash
curl -fsSLO https://raw.githubusercontent.com/heidrickla/sslreverseproxy/main/install.sh && chmod +x install.sh && sudo ./install.sh
```

The script takes over a container made with `server/docker-compose.yml`, with its data, settings and API-key pepper. If the new version does not start, the old one is put back with its data as it was. Then:

1. If another proxy (nginx, a load balancer) stands in front of the console or its API, add its address to the settings file as `Security__TrustedProxies__0=<address>` and run `install.sh` again. Forwarded addresses are now ignored until you do, so all visitors through that proxy share one request limit and one address in the audit log. The audit log shows the address to enter. The file is `/etc/sslreverseproxy/.env`, or `~/.config/sslreverseproxy/.env` when installed without root.
2. If API keys are refused, they were made under a pepper that has since been replaced: the start command in the old README made a new one on every run. Sign in with a passkey, or with a key made since the last start, issue new keys and revoke the old ones. Without either, `sudo ./install.sh uninstall --delete-data` and a new installation are the way back in; this deletes the servers, rules and users too. Do not run the old command again.
3. Read client addresses in audit entries from before the upgrade with care, since a client may have chosen them.

To stay with the compose file, set `SSLRP_API_KEY_PEPPER` to the value in use now for the first start of this version. The app writes it down once an API key has been accepted, and the variable is not needed after that.

### Security

- A client could choose the address its requests were limited and audited under by sending `X-Forwarded-For`, when `Security:TrustedProxies` was empty, which is the default. A new address on each request also got around the request limit. The header now counts only from the proxies listed there and from the app's own Caddy. The allow and deny lists of proxy rules did not depend on this setting and were not affected.
- Production no longer writes an administrator's API key to the log on the first start.

### Added

- `install.sh` installs, changes, upgrades and removes the app with Docker or Podman.
- First-run setup in the browser: a one-time link from the server creates the administrator with a passkey and gives the console its domain and certificate.
- Caddy can serve the console itself at a domain (`Console:Domain`). No rule may use that name.
- A container image for amd64 and arm64, with the web pages in it.

### Changed

- In Production the first start no longer creates a "Bootstrap Admin"; the setup link creates the administrator. Development still creates one.
- The proxy starts again with the service after a restart, unless it was stopped in the console.
- Passkeys follow the console's address when `Passkeys:RelyingPartyId` is not set, without a restart.
- The compose file builds from the repository's root and no longer needs `SSLRP_API_KEY_PEPPER`.

### Fixed

- Starting with a new `SSLRP_API_KEY_PEPPER`, as the README's command did on every run, made every API key useless. The pepper is now made once, kept beside the database and never replaced.
- The compose setup served no web pages.
