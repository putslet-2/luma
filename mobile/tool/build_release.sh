#!/usr/bin/env bash
# Builds a store release: Android App Bundle (AAB) for Google Play.
#
#   APP_ENV=production API_URL=https://api.your-domain tool/build_release.sh
#   APP_ENV=staging    API_URL=https://staging-api.your-domain tool/build_release.sh
#
# Refuses development settings, http:// and local-network addresses (the app checks again at start-up).
# Needs android/key.properties for signing (see README, "Android release").
set -euo pipefail
cd "$(dirname "$0")/.."

APP_ENV="${APP_ENV:-}"
API_URL="${API_URL:-}"
case "$APP_ENV" in
  production|staging) ;;
  *) echo "Set APP_ENV to production or staging." >&2; exit 1 ;;
esac
if [[ ! "$API_URL" =~ ^https://[^/?#@]+(/[^?#]*)?$ ]]; then
  echo "API_URL must be an https:// address (no query, fragment or credentials)." >&2; exit 1
fi
host="${API_URL#https://}"; host="${host%%/*}"; host="${host%%:*}"
if [[ "$host" =~ ^(localhost|127\.|10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.|169\.254\.)|\.(local|lan|internal|localhost)$ ]]; then
  echo "API_URL points at a local or private network address ($host)." >&2; exit 1
fi
if [[ "$APP_ENV" == production && "$host" =~ (^|\.)(ngrok\.io|ngrok\.app|ngrok\.dev|ngrok-free\.app|ngrok-free\.dev|trycloudflare\.com|loca\.lt|localtunnel\.me|serveo\.net|localhost\.run|lhr\.life|pinggy\.link|pinggy\.io|devtunnels\.ms)$ ]]; then
  echo "API_URL is a temporary tunnel ($host). Production needs a stable https API." >&2; exit 1
fi

flutter build appbundle --release \
  --dart-define=APP_ENV="$APP_ENV" \
  --dart-define=API_URL="$API_URL" \
  --obfuscate --split-debug-info=build/symbols/android
echo "Bundle: build/app/outputs/bundle/release/app-release.aab"
echo "Keep build/symbols/android (needed to read crash reports); don't ship it."
