#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
compose=(docker compose --project-name homemaint-preview --file "$script_dir/compose.yaml"
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env")

"${compose[@]}" config --quiet
status=0
for slot in dev release branch; do
  if ! "${compose[@]}" pull "$slot"; then
    printf 'Preview %s: pull failed; leaving the existing container running.\n' "$slot" >&2
    status=1
  elif ! "${compose[@]}" up --detach --no-deps --pull never --wait --wait-timeout 90 "$slot"; then
    printf 'Preview %s: reconciliation or health check failed.\n' "$slot" >&2
    status=1
  fi
done
exit "$status"