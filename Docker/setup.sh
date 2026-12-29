#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
unit_dir="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"

docker compose --project-name homemaint-preview --file "$script_dir/compose.yaml" \
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env" config --quiet

install -d -m 0700 "$config_dir/docker-preview" "$unit_dir"
install -m 0600 "$script_dir/compose.yaml" "$config_dir/docker-preview/"
install -m 0700 "$script_dir/reconcile.sh" "$config_dir/docker-preview/"
install -m 0644 "$script_dir/homemaint-preview.service" "$script_dir/homemaint-preview.timer" "$unit_dir/"
systemctl --user daemon-reload
systemctl --user enable --now homemaint-preview.timer