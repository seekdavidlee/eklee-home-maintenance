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

report_schedule() {
  local timer service property value next_check='' last_check='' load_state='' timer_state=''
  local service_state='' started='' invocation='' latest next_epoch now_epoch remaining

  printf '\n'
  if ! timer=$(systemctl --user show homemaint-preview.timer \
    --property=LoadState,SubState,LastTriggerUSec,NextElapseUSecRealtime 2>/dev/null); then
    printf 'Next scheduled update check: cannot query user systemd timer\n'
    return
  fi
  while IFS='=' read -r property value; do
    case "$property" in
      LoadState) load_state=$value ;;
      SubState) timer_state=$value ;;
      LastTriggerUSec) last_check=$value ;;
      NextElapseUSecRealtime) next_check=$value ;;
    esac
  done <<< "$timer"

  if [[ -n "$last_check" && "$last_check" != n/a ]]; then
    printf 'Last scheduled update check: %s\n' "$last_check"
  fi
  if service=$(systemctl --user show homemaint-preview.service \
    --property=ActiveState,ExecMainStartTimestamp,InvocationID 2>/dev/null); then
    while IFS='=' read -r property value; do
      case "$property" in
        ActiveState) service_state=$value ;;
        ExecMainStartTimestamp) started=$value ;;
        InvocationID) invocation=$value ;;
      esac
    done <<< "$service"
  fi

  if [[ -n "$next_check" && "$next_check" != n/a ]]; then
    if next_epoch=$(date -d "$next_check" +%s 2>/dev/null) && now_epoch=$(date +%s); then
      remaining=$((next_epoch - now_epoch))
      if (( remaining < 0 )); then
        remaining=0
      fi
      printf 'Next update check in %d mins %d secs\n' "$((remaining / 60))" "$((remaining % 60))"
    else
      printf 'Next scheduled update check: %s\n' "$next_check"
    fi
  elif [[ "$timer_state" == running && -n "$service" ]]; then
    printf 'Next scheduled update check: not yet scheduled (updater: %s)\n' "${service_state:-unknown}"
  elif [[ "$load_state" != loaded ]]; then
    printf 'Next scheduled update check: timer not loaded (%s)\n' "${load_state:-unknown}"
  else
    printf 'Next scheduled update check: none reported (timer: %s)\n' "${timer_state:-unknown}"
  fi

  if [[ "$service_state" == activating || "$service_state" == active ]]; then
    printf 'Update in progress (started: %s)\n' "${started:-unknown}"
    if [[ "$invocation" =~ ^[[:xdigit:]]{32}$ ]] &&
      latest=$(journalctl --user --user-unit=homemaint-preview.service \
        "_SYSTEMD_INVOCATION_ID=$invocation" --lines=1 --output=json --no-pager --quiet 2>/dev/null |
        jq -er '[ (.__REALTIME_TIMESTAMP | tonumber / 1000000 | floor | todateiso8601),
          (.MESSAGE | strings | gsub("[[:cntrl:]]"; " ")) ] | join(" | ")') && [[ -n "$latest" ]]; then
      printf 'Latest update log: %s\n' "$latest"
    else
      printf 'Latest update log: no entry available for this run\n'
    fi
  fi
}

report_schedule
exit "$status"
