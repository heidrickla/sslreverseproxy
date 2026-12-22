#!/usr/bin/env bash
# check_image.sh <image>: the built image has its Caddy modules, hybrid TLS and pages, runs unprivileged and starts.
# The forge's jobs share the runner host's Docker daemon, so the container gets this run's name and is removed on every exit.
set -euo pipefail
image=$1
name="sslrp-ci-${GITHUB_RUN_ID:-$$}-${GITHUB_RUN_ATTEMPT:-1}"
trap 'docker rm -fv "$name" > /dev/null 2>&1 || true' EXIT

modules=$(docker run --rm --entrypoint caddy "$image" list-modules)
grep -qx 'http.handlers.rate_limit' <<< "$modules"
grep -qx 'dns.providers.cloudflare' <<< "$modules"
# .NET's TLS (health checks, alerts, HTTPS on the control API) gets hybrid key exchange from the image's OpenSSL.
kems=$(docker run --rm --entrypoint openssl "$image" list -kem-algorithms)
grep -q 'X25519MLKEM768' <<< "$kems"
# The image runs unprivileged, and its Caddy binds a port below 1024 by its file capability alone.
[ "$(docker run --rm --entrypoint id "$image" -u)" != 0 ]
bound=0
docker run --rm --sysctl net.ipv4.ip_unprivileged_port_start=1024 --entrypoint timeout "$image" 5 caddy respond --listen :80 ok || bound=$?
[ "$bound" = 124 ]

docker run -d --name "$name" "$image"
for _ in $(seq 1 60); do
  [ "$(docker inspect -f '{{.State.Running}}' "$name")" = true ] || break
  if docker exec "$name" curl -fsS http://localhost:8080/api/health; then
    docker exec "$name" test -f /data/sslrp.db
    # A pepper of its own, the pages, and a setup link: what a first run needs, with no setting given.
    [ "$(docker exec "$name" stat -c %a /data/sslrp.db.pepper)" = 600 ]
    page=$(docker exec "$name" curl -fsS http://localhost:8080/)
    grep -q '<div id="root">' <<< "$page"
    script=$(grep -o '/assets/[^"]*\.js' <<< "$page" | head -n 1)
    docker exec "$name" curl -fsS -o /dev/null "http://localhost:8080$script"
    link=$(docker exec "$name" dotnet SslReverseProxy.Api.dll setup-link)
    grep -Eq '^http://localhost:8080/#setup=([0-9A-Z]{4}-){4}[0-9A-Z]{4}$' <<< "$link"
    exit 0
  fi
  sleep 1
done
docker logs "$name" 2>&1
exit 1
