#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
project="urbanist-e2e-$(node -p 'crypto.randomUUID()')"
compose=(docker compose --env-file /dev/null -p "$project" -f docker-compose.yml -f docker-compose.e2e.yml)

cleanup() {
  "${compose[@]}" down --volumes --rmi local
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up --build --wait --wait-timeout 180
address=$("${compose[@]}" port frontend 80)
export E2E_BASE_URL="http://$address"
(cd frontend && ./node_modules/.bin/playwright test "$@")
