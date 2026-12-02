#!/bin/bash
set -eu
mountpoint -q /data || { echo 'Persistent /data mount is required.' >&2; exit 1; }
if [ -f /data/home-maintenance.db ]; then
    journal_mode=$(sqlite3 /data/home-maintenance.db 'PRAGMA journal_mode;')
    [ "$journal_mode" = delete ] || { echo 'Only SQLite DELETE journal mode is supported on this share. Convert offline before deployment.' >&2; exit 1; }
fi
jq -n '{
    VITE_AZURE_AD_CLIENT_ID: env.VITE_AZURE_AD_CLIENT_ID,
    VITE_AZURE_AD_AUTHORITY: env.VITE_AZURE_AD_AUTHORITY,
    VITE_AZURE_AD_REDIRECT_URI: env.VITE_AZURE_AD_REDIRECT_URI,
    VITE_API_SCOPE: env.VITE_API_SCOPE,
    VITE_API_BASE_URL: "/api"
}' > /srv/www/config.json
dotnet Eklee.HomeMaintenance.dll &
api_pid=$!
nginx -g 'daemon off;' &
web_pid=$!
trap 'kill "$api_pid" "$web_pid" 2>/dev/null || true; wait; exit 0' TERM INT
set +e
wait -n "$api_pid" "$web_pid"
status=$?
kill "$api_pid" "$web_pid" 2>/dev/null || true
wait
exit "$status"