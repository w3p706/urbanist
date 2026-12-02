#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ -z "${E2E_BASE_URL:-}" ]]; then
  project="urbanist-shots-$(node -p 'crypto.randomUUID()')"
  compose=(docker compose --env-file /dev/null -p "$project" -f docker-compose.yml -f docker-compose.e2e.yml)

  cleanup() {
    "${compose[@]}" down --volumes --rmi local >/dev/null 2>&1 || true
  }
  trap cleanup EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM

  "${compose[@]}" up --build --wait --wait-timeout 180
  address=$("${compose[@]}" port frontend 80)
  export E2E_BASE_URL="http://$address"
fi

node frontend/scripts/capture-landing-screenshots.mjs
