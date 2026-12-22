#!/bin/sh
# Installs SSL Reverse Proxy as one container on this Linux computer. Run it again to change a setting.
set -eu

NAME=sslreverseproxy
PUBLISHED=ghcr.io/heidrickla/sslreverseproxy:latest
LOCAL=localhost/sslreverseproxy:local
LABEL=io.github.heidrickla.sslreverseproxy
APP=SslReverseProxy.Api.dll

usage() {
    cat <<USAGE
Usage: ./install.sh [command] [options]

Commands
  install             install, or change a setting of what is installed (the default)
  link                make a new one-time link to create the administrator
  upgrade             move to the current version; keys, certificates and settings stay
  uninstall           remove the app and keep its data; with --delete-data, remove that too

Options for install
  --domain NAME       serve the console at https://NAME ("" to go back to choosing in the browser)
  --email ADDRESS     where the certificate authority may write to
  --http-port PORT    instead of 80      --https-port PORT    instead of 443
  --console-port PORT instead of 8080, open on this computer only
  --yes               ask nothing
USAGE
}

say() { printf '%s\n' "$@"; }
fail() { printf '\n%s\n' "$*" >&2; exit 1; }

# ---- What was asked

command=install
yes=0 delete_data=0
new_domain='' new_email='' new_http='' new_https='' new_console=''
set_domain=0 set_email=0
case ${1:-} in install | link | upgrade | uninstall) command=$1; shift ;; esac
while [ $# -gt 0 ]; do
    case $1 in
        --domain | --email | --http-port | --https-port | --console-port) [ $# -ge 2 ] || fail "$1 needs a value." ;;
    esac
    case $1 in
        --domain) new_domain=$2 set_domain=1; shift ;;
        --email) new_email=$2 set_email=1; shift ;;
        --http-port) new_http=$2; shift ;;
        --https-port) new_https=$2; shift ;;
        --console-port) new_console=$2; shift ;;
        --yes | -y) yes=1 ;;
        --delete-data) delete_data=1 ;;
        -h | --help) usage; exit 0 ;;
        *) usage >&2; fail "Unknown option: $1" ;;
    esac
    shift
done
case $command in
    install) [ "$delete_data" = 0 ] || fail "--delete-data goes with uninstall." ;;
    *) [ "$set_domain$set_email$new_http$new_https$new_console" = 00 ] || fail "Settings are changed with: ./install.sh install" ;;
esac

# Reads an answer from the terminal, even when the script itself comes through a pipe.
ask() { # prompt, default
    printf '%s' "$1" >/dev/tty
    IFS= read -r answer </dev/tty || answer=''
    [ -n "$answer" ] || answer=$2
}
interactive() { [ "$yes" = 0 ]; }
confirm() { # question
    interactive || return 0
    ask "$1 [Y/n] " y
    case $answer in [Yy]*) return 0 ;; *) fail "Nothing was changed." ;; esac
}
if interactive && [ "$command" != link ] && ! (: >/dev/tty) 2>/dev/null; then
    fail "There is no terminal to ask on. Add --yes to go ahead without questions."
fi

# ---- What is here

[ "$(uname -s)" = Linux ] || fail "This installs on Linux. On another system, run it in a Linux virtual machine."
case $(uname -m) in
    x86_64 | amd64 | aarch64 | arm64) ;;
    *) fail "This runs on 64-bit Intel, AMD and ARM processors, not on $(uname -m)." ;;
esac

engine=''
if command -v docker >/dev/null 2>&1; then
    if docker info >/dev/null 2>&1; then
        engine=docker
    elif ! command -v podman >/dev/null 2>&1; then
        [ "$(id -u)" = 0 ] || fail "Docker is installed, but you may not use it, or it is not running. Try: sudo ./install.sh"
        fail "Docker is installed but not running. Start it with: systemctl enable --now docker"
    fi
fi
if [ -z "$engine" ]; then
    command -v podman >/dev/null 2>&1 || fail "Docker or Podman is needed first. Install one and run this again:
  Ubuntu, Debian:  sudo apt install docker.io
  Fedora:          sudo dnf install podman
  Arch:            sudo pacman -S docker && sudo systemctl enable --now docker"
    podman info >/dev/null 2>&1 || fail "Podman is installed but does not work for this user. Run 'podman info' to see why."
    engine=podman
fi

if [ "$(id -u)" = 0 ]; then dir=/etc/sslreverseproxy; else dir=${XDG_CONFIG_HOME:-$HOME/.config}/sslreverseproxy; fi
env_file=$dir/.env
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)

exists() { "$engine" container inspect "$1" >/dev/null 2>&1; }
running() { [ "$("$engine" container inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }
label() { "$engine" container inspect -f "{{index .Config.Labels \"$LABEL.$1\"}}" "$NAME" 2>/dev/null || true; }
setting() { # name, optional default; the last line of that name wins, as it does for the engine
    value=$(sed -n "s/^$1=//p" "$env_file" 2>/dev/null | tail -n 1)
    printf '%s' "${value:-${2:-}}"
}

if exists "$NAME"; then
    used=$(label env)
    [ -n "$used" ] || fail "A container named $NAME is already here and this script did not make it. Remove or rename it first."
    [ "$used" = "$env_file" ] || fail "This was installed by another user, with its settings in $used. Run this as that user (often: sudo ./install.sh)."
fi
if [ -e "$env_file" ] && [ ! -r "$env_file" ]; then fail "$env_file cannot be read. Run this as the user who installed it."; fi

# ---- The app in its container

healthy() { # waits up to two minutes
    tries=0
    while [ $tries -lt 120 ]; do
        running "$NAME" || return 1
        "$engine" exec "$NAME" curl -fsS -o /dev/null http://localhost:8080/api/health 2>/dev/null && return 0
        tries=$((tries + 1))
        sleep 1
    done
    return 1
}

show_link() {
    status=0
    link=$("$engine" exec "$NAME" dotnet "$APP" setup-link 2>/dev/null) || status=$?
    port=$(setting Console__Port 8080)
    case $status in
        0) ;;
        3)
            domain=$(setting Console__Domain '')
            say "" "It has an administrator. Sign in at ${domain:+https://$domain or }http://localhost:$port."
            return 0 ;;
        *) fail "The app did not make a setup link. See: $engine logs $NAME" ;;
    esac
    say ""
    say "Open this link to create the administrator. It works once, for one hour:"
    say ""
    say "  $link"
    say ""
    case $link in
        http://localhost*)
            if [ -n "${SSH_CONNECTION:-}" ]; then
                address=$(printf '%s' "$SSH_CONNECTION" | cut -d ' ' -f 3)
                say "It opens on this computer only. From yours, run this first and leave it open:"
                say ""
                say "  ssh -N -L $port:localhost:$port ${SUDO_USER:-$(id -un)}@$address"
                say ""
            fi ;;
        *)
            say "The page opens once the certificate is there, usually within a minute. If it does not,"
            say "http://localhost:$port on this computer takes the same code and shows what is wrong."
            say "" ;;
    esac
    say "Lost it, or too late? Make another with: ./install.sh link"
}

if [ "$command" = link ]; then
    exists "$NAME" || fail "It is not installed for this user yet. Run: ./install.sh"
    running "$NAME" || "$engine" start "$NAME" >/dev/null || fail "The app does not start. See: $engine logs $NAME"
    healthy || fail "The app does not answer. See: $engine logs $NAME"
    show_link
    exit 0
fi

volume=$(setting SSLRP_VOLUME sslreverseproxy-data)
has_volume() { "$engine" volume inspect "$1" >/dev/null 2>&1; }

if [ "$command" = uninstall ]; then
    if ! exists "$NAME" && ! has_volume "$volume" && [ ! -e "$env_file" ]; then fail "It is not installed for this user."; fi
    if [ "$delete_data" = 1 ]; then
        say "This removes the app and deletes its data for good: rules, users, API keys, certificates"
        say "(volume $volume) and settings ($env_file)."
        if interactive; then
            ask "Type delete to go ahead: " ''
            [ "$answer" = delete ] || fail "Nothing was changed."
        fi
    else
        say "This stops and removes the app. The sites it serves go offline. Its data stays."
        confirm "Go ahead?"
    fi
    if exists "$NAME"; then "$engine" rm -f "$NAME" >/dev/null; fi
    for image in "$LOCAL" "$PUBLISHED"; do "$engine" image rm "$image" >/dev/null 2>&1 || true; done
    if [ "$(setting SSLRP_PODMAN_RESTART 0)" = 1 ]; then
        if [ "$(id -u)" = 0 ]; then systemctl disable podman-restart.service >/dev/null 2>&1 || true
        else systemctl --user disable podman-restart.service >/dev/null 2>&1 || true; fi
    fi
    if [ "$delete_data" = 1 ]; then
        if has_volume "$volume"; then "$engine" volume rm "$volume" >/dev/null; fi
        rm -f "$env_file"
        rmdir "$dir" 2>/dev/null || true
        say "Removed, with its data."
    else
        say "Removed. Kept: the data (volume $volume) and the settings ($env_file)."
        say "Install again to go on with them, or delete them with: ./install.sh uninstall --delete-data"
    fi
    exit 0
fi

# ---- What to do

# An installation made with server/docker-compose.yml has its container named by compose.
old=''
if ! exists "$NAME" && [ ! -e "$env_file" ]; then
    for candidate in $("$engine" ps -a --filter label=com.docker.compose.service=controlplane --format '{{.Names}}'); do
        case $("$engine" container inspect -f '{{.Config.Entrypoint}}' "$candidate") in *"$APP"*) ;; *) continue ;; esac
        [ -z "$old" ] || fail "There are two earlier installations, $old and $candidate. Remove the one you do not use, then run this again."
        old=$candidate
    done
fi
if [ -n "$old" ]; then
    volume=$("$engine" container inspect -f '{{range .Mounts}}{{if eq .Destination "/data"}}{{.Name}}{{end}}{{end}}' "$old")
    [ -n "$volume" ] || fail "The container $old keeps its data outside a volume, which this script does not handle. See docs/install.md."
fi
if [ "$command" = upgrade ] && ! exists "$NAME" && [ -z "$old" ]; then fail "It is not installed for this user yet. Run: ./install.sh"; fi

valid_domain() { printf '%s' "$1" | grep -Eq '^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]([a-z0-9-]*[a-z0-9])$'; }
valid_email() { printf '%s' "$1" | grep -Eq '^[^][{}<>()",;:[:space:]@]+@[^][{}<>()",;:[:space:]@]+$'; }
domain_help="That is not a full domain name. Give one such as proxy.example.com, without https:// or a path."
email_help="That is not an email address."

from_old() { "$engine" container inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$old" | sed -n "s/^$1=//p"; }
domain=$(setting Console__Domain '')
email=$(setting Proxy__AcmeContactEmail '')
[ -z "$old" ] || email=$(from_old Proxy__AcmeContactEmail)
http=${new_http:-$(setting SSLRP_HTTP_PORT 80)}
https=${new_https:-$(setting SSLRP_HTTPS_PORT 443)}
console=${new_console:-$(setting Console__Port 8080)}

if [ "$set_domain" = 1 ]; then
    domain=$(printf '%s' "$new_domain" | tr '[:upper:]' '[:lower:]')
    [ -z "$domain" ] || valid_domain "$domain" || fail "$domain_help"
fi
if [ "$set_email" = 1 ]; then
    email=$new_email
    [ -z "$email" ] || valid_email "$email" || fail "$email_help"
fi
for port in "$http" "$https" "$console"; do
    case $port in '' | *[!0-9]* | 0* | ??????*) fail "'$port' is not a port number." ;; esac
    [ "$port" -le 65535 ] || fail "'$port' is not a port number."
done
if [ "$http" = "$https" ] || [ "$http" = "$console" ] || [ "$https" = "$console" ]; then fail "The three ports must differ."; fi

say "SSL Reverse Proxy, with $engine"
say ""

if interactive && [ "$command" = install ] && [ "$set_domain" = 0 ]; then
    say "The console can have its own domain name, such as proxy.example.com, pointed at this computer."
    if [ -n "$domain" ]; then prompt="Domain name [$domain]: "; else prompt="Domain name (Enter to decide in the browser): "; fi
    while :; do
        ask "$prompt" "$domain"
        answer=$(printf '%s' "$answer" | tr '[:upper:]' '[:lower:]')
        if [ -z "$answer" ] || valid_domain "$answer"; then domain=$answer; break; fi
        say "$domain_help"
    done
    if [ -n "$domain" ] && [ "$set_email" = 0 ]; then
        while :; do
            ask "Email for certificate notices${email:+ [$email]} (optional): " "$email"
            if [ -z "$answer" ] || valid_email "$answer"; then email=$answer; break; fi
            say "$email_help"
        done
    fi
    say ""
fi

# What the settings file says now, as the running container was given it.
unchanged() {
    [ "$(label settings)" = "$(cksum <"$env_file" | tr ' ' -)" ] &&
        [ "$domain" = "$(setting Console__Domain '')" ] && [ "$email" = "$(setting Proxy__AcmeContactEmail '')" ] &&
        [ "$http $https $console" = "$(setting SSLRP_HTTP_PORT) $(setting SSLRP_HTTPS_PORT) $(setting Console__Port)" ]
}
if [ "$command" = install ] && running "$NAME" && unchanged && healthy; then
    say "It is installed and running, and nothing about it changes."
    show_link
    exit 0
fi

# Rootless engines may not open low ports unless the system allows it.
rootless=0
case $engine in
    docker) case $(docker info -f '{{.SecurityOptions}}') in *rootless*) rootless=1 ;; esac ;;
    podman) [ "$(id -u)" = 0 ] || rootless=1 ;;
esac
if [ $rootless = 1 ]; then
    lowest=$(cat /proc/sys/net/ipv4/ip_unprivileged_port_start 2>/dev/null || echo 1024)
    for port in "$http" "$https"; do
        [ "$port" -ge "$lowest" ] || fail "Port $port needs root here: $engine runs without it. Run this with sudo, or choose ports from $lowest up with --http-port and --https-port."
    done
fi

# Who holds a port, or nothing. Ports of the container about to be replaced do not count.
holder() {
    names=$("$engine" ps --format '{{.Names}} {{.Ports}}' | grep -E "[:.]$1->" | cut -d ' ' -f 1 || true)
    if [ -n "$names" ]; then
        for name in $names; do
            [ "$name" = "$NAME" ] || [ "$name" = "$old" ] || { printf 'the container %s' "$name"; return; }
        done
        return
    fi
    command -v ss >/dev/null 2>&1 || return 0
    line=$(ss -ltnpH "sport = :$1" 2>/dev/null | head -n 1)
    [ -n "$line" ] || return 0
    process=$(printf '%s' "$line" | sed -n 's/.*users:(("\([^"]*\)",pid=\([0-9]*\).*/\1 (process \2)/p')
    printf '%s' "${process:-another program (sudo ss -ltnp shows which)}"
}
check_port() { # port, option
    held=$(holder "$1")
    [ -z "$held" ] || fail "Port $1 is in use by $held. Stop it, or choose another port with $2."
}
check_port "$http" --http-port
check_port "$https" --https-port
check_port "$console" --console-port

# ---- Get the image and say what will happen

build=0
if [ -f "$here/server/Dockerfile" ]; then build=1; fi
get=0
if [ "$command" = upgrade ] || ! exists "$NAME"; then get=1; fi
if [ $get = 1 ]; then
    case $engine in
        docker) store=$(docker info -f '{{.DockerRootDir}}') ;;
        podman) store=$(podman info -f '{{.Store.GraphRoot}}') ;;
    esac
    if [ $build = 1 ]; then need=6; else need=2; fi
    free=$(df -Pk "$store" 2>/dev/null | awk 'NR == 2 { print int($4 / 1048576) }')
    [ -z "$free" ] || [ "$free" -ge $need ] || fail "$store has $free GB free and this needs $need GB. Free some space and run this again."
fi

podman_restart=0
if [ "$engine" = podman ] && command -v systemctl >/dev/null 2>&1; then
    if [ "$(id -u)" = 0 ]; then
        systemctl is-enabled podman-restart.service >/dev/null 2>&1 || podman_restart=1
    else
        systemctl --user is-enabled podman-restart.service >/dev/null 2>&1 || podman_restart=1
    fi
fi

say "This will:"
if [ $get = 1 ]; then
    if [ $build = 1 ]; then say "  - build the app from $here, which can take ten minutes"; else say "  - download the app ($PUBLISHED)"; fi
fi
if [ -n "$old" ]; then
    say "  - take over the installation in the container $old, with its settings and data"
elif has_volume "$volume"; then
    say "  - keep the data that is here (volume $volume)"
else
    say "  - create the volume $volume for its data"
fi
say "  - keep the settings in $env_file, readable by you alone"
say "  - run the container $NAME, open to the network on ports $http and $https,"
say "    and to this computer only on port $console"
if [ $podman_restart = 1 ]; then say "  - enable podman-restart.service, so it comes back after a reboot"; fi
if [ -n "$domain" ]; then
    say "  - serve the console at https://$domain, with a certificate from Let's Encrypt or ZeroSSL"
    if ! getent hosts "$domain" >/dev/null 2>&1; then
        say ""
        say "$domain has no address in DNS yet. The certificate comes once it points at this computer."
    fi
fi
say ""
confirm "Go ahead?"

# ---- Do it, and put everything back if a step fails

undo_volume=0 undo_env=0 undo_old='' undo_name=0 undo_data=0 undo_run=0 undo_image=0 image=''
parked=$NAME-before
finished=0
undo() {
    [ $finished = 0 ] || return 0
    finished=1
    [ $undo_run = 0 ] || "$engine" rm -f "$NAME" >/dev/null 2>&1 || true
    if [ -n "$undo_old" ]; then
        [ $undo_data = 0 ] || data 'rm -f /data/sslrp.db* && cp -p /data/before-upgrade/* /data/' ||
            say "The data could not be put back; it is in before-upgrade in the volume $volume." >&2
        [ $undo_name = 0 ] || "$engine" rename "$parked" "$NAME" >/dev/null 2>&1 || true
        "$engine" start "$undo_old" >/dev/null 2>&1 || true
    fi
    [ $undo_image = 0 ] || "$engine" image rm "$image" >/dev/null 2>&1 || true
    [ $undo_volume = 0 ] || "$engine" volume rm "$volume" >/dev/null 2>&1 || true
    if [ $undo_env = 1 ]; then rm -f "$env_file"; rmdir "$dir" 2>/dev/null || true; fi
    if [ -e "$env_file.before" ]; then mv -f "$env_file.before" "$env_file"; fi
    if [ -n "$undo_old" ]; then say "The version from before is running again, with its data as it was." >&2
    else say "What this run had made is removed again." >&2; fi
}
trap undo EXIT
trap 'exit 130' INT TERM HUP
data() { "$engine" run --rm --network none -v "$volume:/data" --entrypoint sh "$image" -c "$1"; }

if [ $get = 1 ]; then
    if [ $build = 1 ]; then
        # Docker without BuildKit leaves the container of a failed step behind unless told not to.
        tidy=''
        if [ "$engine" = docker ] && ! docker buildx version >/dev/null 2>&1; then tidy=--force-rm; fi
        "$engine" build ${tidy:+"$tidy"} -t "$LOCAL" -f "$here/server/Dockerfile" "$here" ||
            fail "The app could not be built; the lines above say why. Check the internet connection and run this again."
        image=$LOCAL
    else
        "$engine" pull "$PUBLISHED" || fail "The app could not be downloaded. Check the internet connection and run this again."
        image=$PUBLISHED
    fi
    if ! exists "$NAME" && [ -z "$old" ]; then undo_image=1; fi
else
    image=$("$engine" container inspect -f '{{.Image}}' "$NAME")
fi

# The settings. An existing file changes only in the lines asked for.
umask 077
mkdir -p "$dir"
if [ -e "$env_file" ]; then
    cp -p "$env_file" "$env_file.before"
else
    undo_env=1
    {
        say "# Settings of SSL Reverse Proxy. After a change, run ./install.sh again. docs/install.md lists more."
        say "# The app keeps the pepper of its API keys in its data, not here."
        if [ -n "$old" ]; then
            say "# From the container $old:"
            "$engine" container inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$old" |
                grep -E '^(Security|Proxy|Passkeys|Alerts)__[A-Za-z0-9_]+=.' | grep -vE '^Proxy__(ConfigDirectory|AcmeContactEmail)=' || true
        fi
    } >"$env_file"
fi
put() { # name, value
    if [ "$(setting "$1" '')" = "$2" ] && grep -q "^$1=" "$env_file"; then return; fi
    grep -v "^$1=" "$env_file" >"$env_file.new" || true
    printf '%s=%s\n' "$1" "$2" >>"$env_file.new"
    mv -f "$env_file.new" "$env_file"
}
put Console__Domain "$domain"
put Proxy__AcmeContactEmail "$email"
put Console__Port "$console"
put SSLRP_HTTP_PORT "$http"
put SSLRP_HTTPS_PORT "$https"
put SSLRP_VOLUME "$volume"
[ $podman_restart = 0 ] || put SSLRP_PODMAN_RESTART 1
chmod 600 "$env_file"
settings=$(cksum <"$env_file" | tr ' ' -)

if ! has_volume "$volume"; then
    "$engine" volume create "$volume" >/dev/null
    undo_volume=1
fi
if exists "$NAME"; then before=$NAME; else before=$old; fi
if [ -n "$before" ]; then
    undo_old=$before
    "$engine" stop "$before" >/dev/null
    data 'rm -rf /data/before-upgrade && mkdir /data/before-upgrade && cp -p /data/sslrp.db* /data/before-upgrade/' ||
        fail "The data could not be copied before the change."
    undo_data=1
    if [ "$before" = "$NAME" ]; then
        "$engine" rm -f "$parked" >/dev/null 2>&1 || true
        "$engine" rename "$NAME" "$parked"
        undo_name=1
    fi
fi

restart=unless-stopped
[ "$engine" = docker ] || restart=always
say "Starting ..."
undo_run=1
"$engine" run -d --name "$NAME" --restart "$restart" \
    -p "$http:80" -p "$https:443" -p "127.0.0.1:$console:8080" \
    --env-file "$env_file" -v "$volume:/data" \
    --label "$LABEL.env=$env_file" --label "$LABEL.settings=$settings" \
    "$image" >/dev/null || fail "The container could not be started; the line above says why."
if ! healthy; then
    say "" "The app's last lines:" >&2
    "$engine" logs --tail 15 "$NAME" >&2 2>&1 || true
    fail "The app did not start."
fi

if [ $podman_restart = 1 ]; then
    if [ "$(id -u)" = 0 ]; then systemctl enable podman-restart.service >/dev/null 2>&1
    else systemctl --user enable podman-restart.service >/dev/null 2>&1 && loginctl enable-linger >/dev/null 2>&1; fi ||
        say "podman-restart.service could not be enabled: start the container yourself after a reboot."
fi

finished=1
rm -f "$env_file.before"
if [ -n "$before" ]; then
    if [ "$before" = "$NAME" ]; then before=$parked; fi
    replaced=$("$engine" container inspect -f '{{.Image}}' "$before")
    "$engine" rm -f "$before" >/dev/null
    [ $get = 0 ] || "$engine" image rm "$replaced" >/dev/null 2>&1 || true
fi

say "" "SSL Reverse Proxy is running."
if [ -t 1 ]; then show_link; else say "Make the link that creates the administrator with: ./install.sh link"; fi
