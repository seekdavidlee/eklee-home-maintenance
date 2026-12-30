#!/usr/bin/env bash
set -euo pipefail

config_dir="$HOME/.config/homemaint"

systemctl --user disable --now homemaint-preview.timer
systemctl --user stop homemaint-preview.service

docker compose --project-name homemaint-preview --file "$config_dir/docker-preview/compose.yaml" \
  --env-file "$config_dir/entra.env" --env-file "$config_dir/domains.env" down