#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
unit_dir="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
install_dir="$config_dir/docker-preview"

install -d -m 0700 "$install_dir"
for slot in dev release branch; do
  key_file="$install_dir/smtp-$slot.env"
  if [[ ! -e "$key_file" ]]; then
    (
      temp_file=$(mktemp "$install_dir/.smtp-$slot.XXXXXX")
      trap 'rm -f -- "$temp_file"' EXIT
      key=$(openssl rand -base64 32)
      printf 'EmailReminders__EncryptionKey=%s\n' "$key" > "$temp_file"
      ln -T -- "$temp_file" "$key_file"
    )
  fi
done

data_dirs=$(docker compose --project-name homemaint-preview --file "$script_dir/compose.yaml" \
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env" \
  config --no-path-resolution --format json | jq -r '
    [.services[].volumes[] | select(.type == "bind" and .target == "/data") | .source]
    | if all(.[]; startswith("/") and (contains("\n") | not)) then .[]
      else error("Preview data directories must be absolute paths without newlines") end')

while IFS= read -r data_dir; do
  [[ -n "$data_dir" ]] || continue
  [[ -d "$data_dir" ]] && continue
  if [[ -e "$data_dir" || -L "$data_dir" ]]; then
    printf 'Preview data path is not a directory: %s\n' "$data_dir" >&2
    exit 1
  fi
  if ! sudo -n install -d -m 0700 -o 1654 -g 1654 -- "$data_dir"; then
    printf 'Create %s with owner 1654:1654, or run sudo -v before rerunning setup.\n' "$data_dir" >&2
    exit 1
  fi
done <<< "$data_dirs"

install -d -m 0700 "$unit_dir"
install -m 0600 "$script_dir/compose.yaml" "$install_dir/"
install -m 0700 "$script_dir/reconcile.sh" "$install_dir/"
install -m 0644 "$script_dir/homemaint-preview.service" "$script_dir/homemaint-preview.timer" "$unit_dir/"
systemctl --user daemon-reload
systemctl --user enable --now homemaint-preview.timer

if ! systemctl --user start homemaint-preview.service; then
  printf 'Initial preview reconciliation failed; the timer will retry.\n' >&2
  journalctl --user -u homemaint-preview.service -n 50 --no-pager >&2
  exit 1
fi

docker ps --filter label=com.docker.compose.project=homemaint-preview