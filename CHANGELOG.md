# Changelog

## Unreleased

### Added

- `install.sh` installs, changes, upgrades and removes the app with Docker or Podman.
- First-run setup in the browser: a one-time link from the server creates the administrator with a passkey and gives the console its domain and certificate.
- The container image contains the web pages, and the API serves them.
- Caddy can serve the console itself at a domain (`Console:Domain`). No rule may use that name.
- A workflow that publishes the container image for amd64 and arm64 on a release tag.

### Changed

- In Production the first start no longer creates a "Bootstrap Admin" or writes an API key to the log. Development still does.
- The proxy starts again with the service after a restart, unless it was stopped in the console.
- Passkeys follow the console's address when `Passkeys:RelyingPartyId` is not set, without a restart.
- The compose file builds from the repository's root and no longer needs `SSLRP_API_KEY_PEPPER`.

### Fixed

- Starting with a new `SSLRP_API_KEY_PEPPER`, as the README's command did on every run, made every API key useless. The pepper is now made once, kept beside the database and never replaced.
- The compose setup served no web pages.
- A client could choose the address its requests were counted and audited under by sending `X-Forwarded-For` when `Security:TrustedProxies` was empty.
