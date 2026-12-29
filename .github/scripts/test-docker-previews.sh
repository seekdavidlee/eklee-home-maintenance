#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

test_directory=$(mktemp -d)
trap 'rm -rf "$test_directory"' EXIT
export COMMAND_LOG="$test_directory/commands"

docker() {
  [[ "$1 $2 $3" == 'compose --project-name homemaint-preview' ]] || return 1
  [[ "$4" == --file ]] || return 1
  if [[ "$SCENARIO" == teardown ]]; then
    [[ "$5" == "$HOME/.config/homemaint/docker-preview/compose.yaml" ]] || return 1
  else
    [[ "$5" == */Docker/compose.yaml ]] || return 1
  fi
  [[ "$6" == --env-file && "$7" == "$HOME/.config/homemaint/entra.env" ]] || return 1
  [[ "$8" == --env-file && "$9" == "$HOME/.config/homemaint/domains.env" ]] || return 1
  shift 9
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  case "$*" in
    down) [[ "$SCENARIO" == teardown ]] ;;
    'config --quiet') [[ "$SCENARIO" != bad-config ]] ;;
    'pull release') [[ "$SCENARIO" != bad-pull ]] ;;
    'pull dev'|'pull branch') ;;
    'up --detach --no-deps --pull never --wait --wait-timeout 90 dev') [[ "$SCENARIO" != bad-health ]] ;;
    'up --detach --no-deps --pull never --wait --wait-timeout 90 release'|'up --detach --no-deps --pull never --wait --wait-timeout 90 branch') ;;
    *) return 1 ;;
  esac
}
export -f docker

for scenario in healthy bad-config bad-pull bad-health; do
  : > "$COMMAND_LOG"
  if SCENARIO="$scenario" bash Docker/reconcile.sh > "$test_directory/output" 2>&1; then
    [[ "$scenario" == healthy ]]
  else
    [[ "$scenario" != healthy ]]
  fi
  if [[ "$scenario" == bad-config ]]; then
    [[ $(<"$COMMAND_LOG") == 'config --quiet' ]]
  else
    [[ $(grep -c '^pull ' "$COMMAND_LOG") == 3 ]]
    grep -q '^up .* branch$' "$COMMAND_LOG"
    if [[ "$scenario" == bad-pull ]]; then
      ! grep -q '^up .* release$' "$COMMAND_LOG" || exit 1
      grep -q 'Preview release: pull failed' "$test_directory/output"
    else
      [[ $(grep -c '^up ' "$COMMAND_LOG") == 3 ]]
    fi
    if [[ "$scenario" == bad-health ]]; then
      grep -q 'Preview dev: reconciliation or health check failed' "$test_directory/output"
    fi
  fi
  echo "PASS preview reconciliation: $scenario"
done

systemctl() {
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  case "$*" in
    '--user disable --now homemaint-preview.timer'|'--user stop homemaint-preview.service') ;;
    *) return 1 ;;
  esac
}
export -f systemctl

: > "$COMMAND_LOG"
SCENARIO=teardown bash Docker/teardown.sh
[[ $(<"$COMMAND_LOG") == $'--user disable --now homemaint-preview.timer\n--user stop homemaint-preview.service\ndown' ]]
echo 'PASS preview teardown: timer and service stopped before Compose down; volumes preserved'