#!/bin/sh
set -eu

: "${IDENTITY_ENDPOINT:?Managed identity endpoint is missing}"
: "${IDENTITY_HEADER:?Managed identity header is missing}"
: "${SCHEDULER_CLIENT_ID:?Scheduler identity is missing}"
: "${SCHEDULER_API_RESOURCE:?API resource is missing}"
: "${SCHEDULER_API_HOST:?API host is missing}"

response=$(printf 'X-IDENTITY-HEADER: %s\n' "$IDENTITY_HEADER" |
  curl --fail --silent --show-error --max-time 15 --header @- --get \
    --data-urlencode 'api-version=2019-08-01' --data-urlencode "resource=$SCHEDULER_API_RESOURCE" \
    --data-urlencode "client_id=$SCHEDULER_CLIENT_ID" "$IDENTITY_ENDPOINT")
token=$(printf '%s' "$response" | jq -er '.access_token | select(type == "string" and test("^[A-Za-z0-9_.-]+$"))')
result=$(printf 'Authorization: Bearer %s\n' "$token" |
  curl --fail --silent --show-error --max-time 240 --proto '=https' --header @- \
    --request POST "https://$SCHEDULER_API_HOST/api/jobs/scheduled")
printf '%s' "$result" | jq -e 'type == "array" and length > 0 and all(.[]; .status == "Skipped" or .status == "Succeeded")' >/dev/null
printf '%s\n' 'Scheduled jobs completed. See the application Jobs page for outcomes.'