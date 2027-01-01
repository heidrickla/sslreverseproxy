# Installing

The short way is `./install.sh`, in the [README](../README.md#install). This page has the rest.

## What the script does

It needs 64-bit Linux on Intel, AMD or ARM, and Docker or Podman; it uses Docker when both are there. It downloads the image `ghcr.io/heidrickla/sslreverseproxy:latest`, which needs 2 GB of free space. Run inside a clone of the repository it builds the image from it, which needs 6 GB; there, `git pull` comes before `./install.sh upgrade`.

| Made | Where |
|---|---|
| Settings, readable by you alone | `/etc/sslreverseproxy/.env` as root, otherwise `~/.config/sslreverseproxy/.env` |
| Data: database, API-key pepper, certificates | the volume `sslreverseproxy-data` |
| The app | the container `sslreverseproxy`, started again after a reboot |

Ports 80 and 443 are open to the network. The console's own port, 8080, is open on this computer only. When a step fails, the script removes what it had made, or starts the version from before with its data as it was.

Building in a clone leaves cached layers behind. `docker system prune` removes them, together with every other unused container, network and image layer.

## The first administrator

`./install.sh link` prints a link with a one-time code. The code is valid for an hour, a new one replaces it, and none can be made once there is an administrator.

Without a domain the link is `http://localhost:8080/...`, because browsers offer passkeys only over HTTPS or on the computer itself. From another computer, open a tunnel first and then the link:

```bash
ssh -N -L 8080:localhost:8080 you@server
```

The setup page asks for the domain when none was given to the script. Point its DNS record at the server first, and let ports 80 and 443 through from the internet; the certificate then comes by itself.

A passkey works only at the address it was made at. After changing the domain, sign in with the recovery key from setup and add a passkey under Settings.

## Without questions

```bash
./install.sh --yes --domain proxy.example.com --email you@example.com
```

Options: `--domain`, `--email`, `--http-port`, `--https-port`, `--console-port`, `--yes`. When its output does not go to a terminal the script leaves the setup link out; run `./install.sh link` for it.

A certificate needs 80 and 443 to reach the app from the internet. Other ports work when a router or load balancer forwards 80 and 443 to them.

## Settings

Add any setting from [server/README.md](../server/README.md#configuration) to the `.env` file as `Section__Key=value`, then run `./install.sh` again. For wildcard certificates over Cloudflare, for example:

```
Proxy__CloudflareApiToken=<token with Zone:Read and DNS:Edit>
```

### Behind another proxy

When nginx, a load balancer or another proxy stands in front of the console, name its address, so that the audit log and the request limit see each visitor's own:

```
Security__TrustedProxies__0=172.17.0.1
```

Until then every visitor counts as that proxy, and the audit log shows the address to put here. A proxy on the same computer appears as the gateway of the container network. Give a range as `172.17.0.0/16`, and a second proxy as `Security__TrustedProxies__1`. For the client addresses that rules allow or deny, set `Proxy__TrustedProxyCidrs` as well.

## Backup

The volume holds everything the `.env` file does not. An upgrade keeps a copy of the database and its pepper from just before it, in `before-upgrade` in the volume. For a copy elsewhere, with the app stopped:

```bash
docker stop sslreverseproxy
docker cp sslreverseproxy:/data - > sslreverseproxy-data.tar
docker start sslreverseproxy
```

The file holds private keys. Keep it as safe as the server.

## From an older installation

`install.sh` finds a container made with `server/docker-compose.yml` and takes it over, with its volume and settings, the pepper included. Run it while that container is still there, as the user who may run Docker. The console, which the compose setup did not serve, is then at `http://localhost:8080` on that computer.

Two things to look at afterwards:

| What | Do |
|---|---|
| Another proxy stands in front of the console | Name it in `Security__TrustedProxies__0` ([above](#behind-another-proxy)). Without that, its visitors share one request limit and one address in the audit log. |
| API keys are refused | They were made under an earlier pepper: the start command in the old README made a new one each time it ran. Sign in with a passkey, or with a key made since the last start, issue new keys, and revoke the old ones. With neither, start over with `./install.sh uninstall --delete-data`. |

Client addresses in the audit log from before the upgrade may have been chosen by the client. The rules' own allow and deny lists were not affected.

A database that has API keys but no kept pepper needs `Security__ApiKeyPepper` set to the value the keys were made with. The app keeps it once a key has been accepted. To stay with the compose file, set `SSLRP_API_KEY_PEPPER` to the value in use for that first start.

## Without the script

[`server/docker-compose.yml`](../server/docker-compose.yml) runs the same image:

```bash
cd server
docker compose up -d --build
docker compose exec controlplane dotnet SslReverseProxy.Api.dll setup-link
```

It reads these from the environment, or from a `.env` file beside it. All are optional.

| Variable | Meaning |
|---|---|
| `SSLRP_DOMAIN` | The console's domain |
| `SSLRP_ACME_EMAIL` | Email for certificate notices |
| `SSLRP_CLOUDFLARE_API_TOKEN` | Token for DNS-01 certificates |
| `SSLRP_PASSKEY_RP_ID`, `SSLRP_PASSKEY_ORIGIN` | The console's host and origin when another edge serves it |
| `SSLRP_SPA_ORIGIN` | Origin of a UI served elsewhere |
| `SSLRP_API_KEY_PEPPER` | Only for a database from before the app kept its own |

Rules and certificates you add are pushed to Caddy from the console. Caddy starts with the service once there is something to serve.


## Additional troubleshooting

- If a rule is refused with `Loopback upstreams are not allowed by policy`, remember that `localhost` in the container is the container itself. Use the intended service's address if policy permits it.
- Safari does not persist the secure session cookie at plain `http://localhost`; use an HTTPS console domain or a supported browser.
- If the console logs `Security:ApiKeyPepper is not set`, follow the guidance above for an older database whose API keys predate a persisted pepper.
