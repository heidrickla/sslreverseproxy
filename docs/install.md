# Installing

The short way is `./install.sh`, in the [README](../README.md#install). This page has the rest.

## What the script does

It needs 64-bit Linux on Intel, AMD or ARM, and Docker or Podman; it uses Docker when both are there. Run inside a clone it builds the image, which needs 6 GB of free space and an internet connection.

| Made | Where |
|---|---|
| Settings, readable by you alone | `/etc/sslreverseproxy/.env` as root, otherwise `~/.config/sslreverseproxy/.env` |
| Data: database, API-key pepper, certificates | the volume `sslreverseproxy-data` |
| The app | the container `sslreverseproxy`, started again after a reboot |

Ports 80 and 443 are open to the network. The console's own port, 8080, is open on this computer only. When a step fails, the script removes what it had made, or starts the version from before with its data as it was.

Building leaves cached layers behind. `docker system prune` removes them, together with every other unused container, network and image layer.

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

## Backup

The volume holds everything the `.env` file does not. An upgrade keeps a copy of the database and its pepper from just before it, in `before-upgrade` in the volume. For a copy elsewhere, with the app stopped:

```bash
docker stop sslreverseproxy
docker run --rm --entrypoint tar -v sslreverseproxy-data:/data localhost/sslreverseproxy:local -C /data -cf - . > sslreverseproxy-data.tar
docker start sslreverseproxy
```

The file holds private keys. Keep it as safe as the server.

## From an older installation

`./install.sh` finds a container made with `server/docker-compose.yml` and takes it over, with its volume and settings, the pepper included.

Before this, the README's start command made a new pepper each time it ran, and API keys made under an earlier one stopped working. Those keys cannot be repaired: sign in with a passkey, or with a key made since the last start, and issue new ones. With neither, start over with `./install.sh uninstall --delete-data`.

A database that has API keys but no kept pepper needs `Security__ApiKeyPepper` set to the value the keys were made with. The app keeps it once a key has been accepted.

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
