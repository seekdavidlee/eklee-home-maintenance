#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"
compose_file="$config_dir/docker-preview/compose.yaml"
if [[ ! -f "$compose_file" ]]; then
  printf 'Installed preview Compose file not found: %s\n' "$compose_file" >&2
  exit 2
fi

compose=(docker compose --project-name homemaint-preview --file "$compose_file"
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env")
config=$("${compose[@]}" config --format json) || exit 2

registry_manifest_digest() {
  docker buildx imagetools inspect "$1" --format '{{json .Manifest}}' |
    jq -er --arg platform "$2" '
      if has("manifests") then
        [.manifests[] | select(
          ([.platform.os, .platform.architecture, .platform.variant] | map(select(. != null)) | join("/")) == $platform
        ) | .digest]
        | if length == 1 then .[0] else error("Expected one manifest for " + $platform) end
      else .digest end
      | strings | select(length > 0)
    '
}

report_slot() {
  local slot=$1 image platform container details running state health manifest expected result
  if ! details=$(jq -er --arg slot "$slot" '
    .services[$slot] | [.image, .platform]
    | if all(.[]; type == "string" and length > 0) then @tsv else error("Missing image or platform for " + $slot) end
  ' <<< "$config"); then
    return 2
  fi
  IFS=$'\t' read -r image platform <<< "$details"
  printf '%s: %s\n' "$slot" "$image"

  if ! container=$("${compose[@]}" ps --all --quiet "$slot"); then
    return 2
  fi
  if [[ -z "$container" ]]; then
    running=- state=missing health=- manifest=-
  elif [[ "$container" == *$'\n'* ]]; then
    printf '%s: expected one preview container\n' "$slot" >&2
    return 2
  else
    details=$(docker container inspect "$container" | jq -er '
      .[0] | [.Image, .State.Status, (.State.Health.Status // "-"), (.ImageManifestDescriptor.digest // "-")] | @tsv
    ') || return 2
    IFS=$'\t' read -r running state health manifest <<< "$details"
    if [[ "$manifest" != - ]]; then
      running=$manifest
    fi
  fi
  printf '  Docker:   %s (%s, health: %s)\n' "$running" "$state" "$health"

  if ! expected=$(registry_manifest_digest "$image" "$platform"); then
    printf '  Registry: unable to resolve the manifest digest for %s\n' "$platform" >&2
    return 2
  fi
  # Older Docker image stores expose only the config digest on the container.
  if [[ "$manifest" == - && "$state" != missing ]]; then
    if ! expected=$(docker buildx imagetools inspect --raw "${image%%@*}@$expected" |
      jq -er '.config.digest | strings | select(length > 0)'); then
      printf '  Registry: unable to resolve the config digest for %s\n' "$platform" >&2
      return 2
    fi
  fi
  printf '  Registry: %s\n' "$expected"
  if [[ "$state" == missing ]]; then
    result='not provisioned'
  elif [[ "$running" != "$expected" ]]; then
    result='image differs'
  elif [[ "$state" != running || ( "$health" != healthy && "$health" != - ) ]]; then
    result='image matches, but container is not ready'
  else
    printf '  Status:   current\n'
    return 0
  fi
  printf '  Status:   %s\n' "$result"
  return 1
}

status=0
for slot in dev release branch; do
  if report_slot "$slot"; then
    continue
  else
    result=$?
    if (( result > status )); then
      status=$result
    fi
  fi
done

if next_check=$(systemctl --user show homemaint-preview.timer \
  --property=NextElapseUSecRealtime --value 2>/dev/null) &&
  [[ -n "$next_check" && "$next_check" != n/a ]] &&
  next_epoch=$(date -d "$next_check" +%s 2>/dev/null) &&
  now_epoch=$(date +%s); then
  remaining=$((next_epoch - now_epoch))
  if (( remaining < 0 )); then
    remaining=0
  fi
  printf '\nNext update check in %d mins %d secs\n' "$((remaining / 60))" "$((remaining % 60))"
else
  printf '\nNext scheduled update check: unavailable\n'
fi
exit "$status"
