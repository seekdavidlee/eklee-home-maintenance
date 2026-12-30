#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
compose=(docker compose --project-name homemaint-preview --file "$script_dir/compose.yaml"
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env")

"${compose[@]}" config --quiet
proxy_network=$("${compose[@]}" config --environment | sed -n 's/^PREVIEW_PROXY_NETWORK=//p')
if [[ -n "$proxy_network" ]]; then
  if [[ ! "$proxy_network" =~ ^[a-zA-Z0-9][a-zA-Z0-9_.-]*$ || "$proxy_network" == bridge ]] ||
    ! docker network inspect --format '{{.Name}}' -- "$proxy_network" >/dev/null; then
    printf 'PREVIEW_PROXY_NETWORK must name an existing user-defined Docker network: %s\n' "$proxy_network" >&2
    exit 1
  fi
fi

attach_proxy_network() {
  local slot=$1 container networks
  container=$("${compose[@]}" ps --quiet "$slot") && [[ -n "$container" ]] || return 1
  networks=$(docker container inspect --format '{{json .NetworkSettings.Networks}}' "$container") || return 1
  if ! jq -e --arg network "$proxy_network" 'has($network)' >/dev/null <<< "$networks"; then
    docker network connect --alias "homemaint-preview-$slot" -- "$proxy_network" "$container"
  fi
}

status=0
for slot in dev release branch; do
  if ! "${compose[@]}" pull "$slot"; then
    printf 'Preview %s: pull failed; leaving the existing container running.\n' "$slot" >&2
    status=1
  elif ! "${compose[@]}" up --detach --no-deps --pull never --wait --wait-timeout 90 "$slot"; then
    printf 'Preview %s: reconciliation or health check failed.\n' "$slot" >&2
    status=1
  elif [[ -n "$proxy_network" ]] && ! attach_proxy_network "$slot"; then
    printf 'Preview %s: could not join proxy network %s.\n' "$slot" "$proxy_network" >&2
    status=1
  fi
done
exit "$status"