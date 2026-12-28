# One image: the control-plane API, the web pages it serves, and the Caddy binary it runs as a
# child process and configures over the loopback admin API. Build it from the repository's root:
#   docker build -f server/Dockerfile .
# Image names are written in full for Podman, which assumes no registry.

# Caddy, the caddy-ratelimit plugin that per-rule rate limits need, and the
# Cloudflare DNS provider for DNS-01 challenges. CI reads these pins from here,
# so tests and the image run the same build.
ARG CADDY_VERSION=2.11.7
ARG CADDY_RATELIMIT=5625512f24f6f59d6f64fb3aafe5eecff0b286db
ARG CADDY_CLOUDFLARE=v0.2.4

FROM docker.io/library/caddy:${CADDY_VERSION}-builder AS caddy
ARG CADDY_VERSION
ARG CADDY_RATELIMIT
ARG CADDY_CLOUDFLARE
# The base image sets CADDY_VERSION=v... itself, which Docker without BuildKit puts above the ARG.
RUN xcaddy build "v${CADDY_VERSION#v}" \
    --with github.com/mholt/caddy-ratelimit@${CADDY_RATELIMIT} \
    --with github.com/caddy-dns/cloudflare@${CADDY_CLOUDFLARE} \
    --output /usr/bin/caddy

FROM docker.io/oven/bun:1.4.3 AS pages
WORKDIR /src
COPY package.json bun.lock ./
RUN bun install --frozen-lockfile
COPY . .
RUN bun run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY server/ .
RUN dotnet restore src/SslReverseProxy.Api/SslReverseProxy.Api.csproj
RUN dotnet publish src/SslReverseProxy.Api/SslReverseProxy.Api.csproj -c Release -o /app --no-restore

# What the image takes from the stages above, and nothing else: with these layers in the build cache, the image is
# built without fetching the Go, Bun and .NET toolchains.
FROM scratch AS made
COPY --from=caddy /usr/bin/caddy /caddy
COPY --from=build /app /app
COPY --from=pages /src/dist /pages

# Ubuntu 26.04 for its OpenSSL 3.5: .NET takes its TLS key exchange from there, and the default
# image's OpenSSL 3.0 has no post-quantum hybrid (X25519MLKEM768).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-resolute AS final
WORKDIR /app

# curl for the compose healthcheck (the .NET runtime images ship without it); setcap for Caddy's ports.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libcap2-bin \
    && rm -rf /var/lib/apt/lists/*

COPY --from=made /caddy /usr/bin/caddy
# The API and Caddy run as the image's app user; Caddy binds 80 and 443 through this capability.
RUN setcap cap_net_bind_service=+ep /usr/bin/caddy

COPY --from=made /app .
COPY --from=made /pages ./wwwroot

# Persisted data (the database, its API-key pepper, the proxy config and Caddy's certificates), owned by the app user.
RUN mkdir -p /data && chown "$APP_UID" /data
VOLUME /data
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__AppDb="Data Source=/data/sslrp.db" \
    Proxy__ConfigDirectory=/data/proxy-config \
    XDG_DATA_HOME=/data

# 8080 = the console and its API; 80/443 = the proxy (Caddy, started by the API).
EXPOSE 8080 80 443

USER $APP_UID

ENTRYPOINT ["dotnet", "SslReverseProxy.Api.dll"]
