#!/usr/bin/env bash
# Installs Playwright's headless shell, and the system packages it needs when a library is missing, as on the
# forge's runner. The packages apt downloads are kept in ~/.cache/chromium-packages, which CI caches, and the next
# run installs them from there. If they no longer fit the runner's image, apt gets its turn again.
set -euo pipefail
kept=$HOME/.cache/chromium-packages

missing() {
  local libraries
  libraries=$(find "$HOME/.cache/ms-playwright" -type f -name chrome-headless-shell -exec ldd {} +)
  [ -z "$libraries" ] || [[ $libraries == *"not found"* ]]
}

bunx playwright install --only-shell chromium
if missing && compgen -G "$kept/*.deb" > /dev/null; then
  dpkg -i "$kept"/*.deb > /dev/null || echo "The kept packages do not fit this image."
fi
if missing; then
  rm -rf "$kept"
  mkdir -p "$kept/partial"
  printf 'Dir::Cache::archives "%s";\nAPT::Keep-Downloaded-Packages "true";\n' "$kept" > "$kept/apt.conf"
  APT_CONFIG=$kept/apt.conf bunx playwright install-deps chromium
  # The console brings its own font, so the fonts for other scripts are not worth unpacking each time.
  rm -f "$kept"/{fonts-{freefont,ipafont,noto,tlwg,unifont,wqy},xfonts}-*.deb
fi
