#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

test_directory=$(mktemp -d)
trap 'rm -rf "$test_directory"' EXIT
export COMMAND_LOG="$test_directory/commands"

docker() {
  case "$*" in
    'network inspect --format {{.Name}} -- proxy')
      printf '%s\n' "$*" >> "$COMMAND_LOG"
      [[ "$SCENARIO" != missing-network ]] ;;
    'container inspect --format {{json .NetworkSettings.Networks}} container-dev')
      printf '%s\n' '{"proxy":{}}' ;;
    'container inspect --format {{json .NetworkSettings.Networks}} container-release'|'container inspect --format {{json .NetworkSettings.Networks}} container-branch')
      printf '%s\n' '{"homemaint-preview_default":{}}' ;;
    'network connect --alias homemaint-preview-release -- proxy container-release'|'network connect --alias homemaint-preview-branch -- proxy container-branch')
      printf '%s\n' "$*" >> "$COMMAND_LOG"
      [[ "$SCENARIO" != network-connect-failure || "$*" == *container-branch ]] ;;
    *) false ;;
  esac && return 0
  [[ "$1" != network ]] || return 1
  if [[ "$*" == 'ps --filter label=com.docker.compose.project=homemaint-preview' ]]; then
    printf '%s\n' "$*" >> "$COMMAND_LOG"
    [[ "$SCENARIO" == setup-success ]]
    return
  fi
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
    'config --environment')
      case "$SCENARIO" in
        shared-network|missing-network|network-connect-failure) printf '%s\n' PREVIEW_PROXY_NETWORK=proxy ;;
      esac ;;
    'ps --quiet dev'|'ps --quiet release'|'ps --quiet branch') printf 'container-%s\n' "$3" ;;
    'config --no-path-resolution --format json')
      [[ "$SCENARIO" == setup-* ]] || return 1
      jq -n --arg missing "$MISSING_DATA_DIR" --arg existing "$EXISTING_DATA_DIR" '{services:{
        dev:{volumes:[{type:"bind",target:"/data",source:$missing}]},
        release:{volumes:[{type:"bind",target:"/data",source:$existing}]},
        branch:{volumes:[{type:"volume",target:"/data",source:"branch-data"}]}
      }}' ;;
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

for scenario in shared-network missing-network network-connect-failure; do
  : > "$COMMAND_LOG"
  if SCENARIO="$scenario" bash Docker/reconcile.sh > "$test_directory/output" 2>&1; then
    [[ "$scenario" == shared-network ]]
  else
    [[ "$scenario" != shared-network ]]
  fi
  if [[ "$scenario" == missing-network ]]; then
    ! grep -q '^pull ' "$COMMAND_LOG" || exit 1
    grep -q 'must name an existing user-defined Docker network' "$test_directory/output"
  else
    [[ $(grep -c '^network connect ' "$COMMAND_LOG") == 2 ]]
    grep -qx 'network connect --alias homemaint-preview-release -- proxy container-release' "$COMMAND_LOG"
    grep -qx 'network connect --alias homemaint-preview-branch -- proxy container-branch' "$COMMAND_LOG"
    if [[ "$scenario" == network-connect-failure ]]; then
      grep -q 'Preview release: could not join proxy network proxy' "$test_directory/output"
    fi
  fi
  echo "PASS preview proxy network: $scenario"
done

systemctl() {
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  case "$*" in
    '--user disable --now homemaint-preview.timer'|'--user stop homemaint-preview.service') ;;
    '--user daemon-reload'|'--user enable --now homemaint-preview.timer') [[ "$SCENARIO" == setup-success || "$SCENARIO" == setup-health-failure ]] ;;
    '--user start homemaint-preview.service') [[ "$SCENARIO" == setup-success ]] ;;
    *) return 1 ;;
  esac
}
export -f systemctl

: > "$COMMAND_LOG"
SCENARIO=teardown bash Docker/teardown.sh
[[ $(<"$COMMAND_LOG") == $'--user disable --now homemaint-preview.timer\n--user stop homemaint-preview.service\ndown' ]]
echo 'PASS preview teardown: timer and service stopped before Compose down; volumes preserved'

sudo() {
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  [[ "$SCENARIO" != setup-failure ]]
}
journalctl() {
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  [[ "$*" == '--user -u homemaint-preview.service -n 50 --no-pager' ]]
}
export -f sudo journalctl
export HOME="$test_directory/home" XDG_CONFIG_HOME="$test_directory/xdg"
export EXISTING_DATA_DIR="$test_directory/existing" MISSING_DATA_DIR="$test_directory/missing with spaces"
mkdir -- "$EXISTING_DATA_DIR"

: > "$COMMAND_LOG"
SCENARIO=setup-success bash Docker/setup.sh
setup_commands=$'config --no-path-resolution --format json\n'"-n install -d -m 0700 -o 1654 -g 1654 -- $MISSING_DATA_DIR"
start_commands=$'\n--user daemon-reload\n--user enable --now homemaint-preview.timer\n--user start homemaint-preview.service'
[[ $(<"$COMMAND_LOG") == "$setup_commands$start_commands"$'\nps --filter label=com.docker.compose.project=homemaint-preview' ]]

key_dir="$HOME/.config/homemaint/docker-preview"
for slot in dev release branch; do
  key_file="$key_dir/smtp-$slot.env"
  [[ $(stat -c '%a' "$key_file") == 600 ]]
  grep -Eq '^EmailReminders__EncryptionKey=[A-Za-z0-9+/]{43}=$' "$key_file"
  cp -- "$key_file" "$test_directory/smtp-$slot.env"
done
[[ $(sort -u "$key_dir"/smtp-*.env | wc -l) == 3 ]]
SCENARIO=setup-success bash Docker/setup.sh > "$test_directory/output"
for slot in dev release branch; do
  cmp -s "$key_dir/smtp-$slot.env" "$test_directory/smtp-$slot.env"
done
echo 'PASS preview setup: creates and preserves distinct private SMTP encryption keys'

: > "$COMMAND_LOG"
if SCENARIO=setup-health-failure bash Docker/setup.sh > "$test_directory/output" 2>&1; then
  echo 'Setup unexpectedly succeeded after initial reconciliation failed.' >&2
  exit 1
fi
grep -q 'the timer will retry' "$test_directory/output"
[[ $(<"$COMMAND_LOG") == "$setup_commands$start_commands"$'\n--user -u homemaint-preview.service -n 50 --no-pager' ]]

: > "$COMMAND_LOG"
if SCENARIO=setup-failure bash Docker/setup.sh > "$test_directory/output" 2>&1; then
  echo 'Setup unexpectedly succeeded after directory creation failed.' >&2
  exit 1
fi
grep -q 'owner 1654:1654' "$test_directory/output"
[[ $(<"$COMMAND_LOG") == "$setup_commands" ]]
echo 'PASS preview setup: creates missing directories and reports the initial reconciliation result'