#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."

if [[ -n "${E2E_BASE_URL:-}" ]]; then
  curl -fsS "${E2E_BASE_URL%/}/api/health" >/dev/null
  cd frontend
  exec ./node_modules/.bin/playwright test "$@"
fi

project="urbanist-e2e-$(node -p 'crypto.randomUUID()')"
compose=(docker compose --env-file /dev/null -p "$project" -f docker-compose.yml -f docker-compose.e2e.yml)

cleanup() {
  if [[ "${E2E_PRUNE_IMAGES:-0}" == "1" ]]; then
    "${compose[@]}" down --volumes --remove-orphans --rmi local
  else
    "${compose[@]}" down --volumes --remove-orphans
  fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up --build --wait --wait-timeout 180
address=$("${compose[@]}" port frontend 80)
export E2E_BASE_URL="http://$address"
(cd frontend && ./node_modules/.bin/playwright test "$@")
