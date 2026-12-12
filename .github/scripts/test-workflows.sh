#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

test_directory=$(mktemp -d)
trap 'rm -rf "$test_directory"' EXIT
export COMMAND_LOG="$test_directory/commands"
export RESOURCE_GROUP=hm-test-rg CONTAINER_APP_NAME=hm-test-app
export APP_URL=https://hm-test.example.com
export IMAGE
IMAGE="ghcr.io/example/eklee-home-maintenance@sha256:$(printf 'a%.0s' {1..64})"
export GITHUB_RUN_ID=123 GITHUB_RUN_ATTEMPT=1
export APP_JSON='{"properties":{"configuration":{"activeRevisionsMode":"Multiple","ingress":{"fqdn":"hm-test.example.com","traffic":[{"revisionName":"new","weight":100}]}},"latestReadyRevisionName":"new","template":{"scale":{"minReplicas":1,"maxReplicas":1},"containers":[{"name":"home-maintenance","volumeMounts":[{"mountPath":"/data","volumeName":"sqlite"}]}],"volumes":[{"name":"sqlite","storageType":"AzureFile"}]}}}'
export OLD_REVISIONS='[{"name":"old-active","properties":{"active":true}},{"name":"old-inactive","properties":{"active":false}}]'
export NEW_REVISIONS
NEW_REVISIONS=$(jq -n --arg image "$IMAGE" '[{name:"new",properties:{active:true,healthState:"Healthy",provisioningState:"Provisioned",template:{containers:[{name:"home-maintenance",image:$image}]}}}]')
export JOBS_JSON='[{"name":"hm-test-scheduler","properties":{"configuration":{"triggerType":"Schedule"},"template":{"containers":[{"name":"scheduler","command":["/bin/sh"],"args":["/app/invoke-scheduled-jobs.sh"],"env":[{"name":"SCHEDULER_API_HOST","value":"hm-test.example.com"}]}]}}}]'

az() {
  printf '%s\n' "$*" >> "$COMMAND_LOG"
  case "$1 $2 $3" in
    'group show --name')
      case "$SCENARIO" in
        untagged) printf '%s\n' '{"tags":{}}' ;;
        bad-infra-tag) printf '%s\n' '{"tags":{"infraRevision":"01"}}' ;;
        group-forbidden) return 1 ;;
        *) printf '%s\n' '{"tags":{"infraRevision":"1"}}' ;;
      esac ;;
    'containerapp show --name') printf '%s\n' "$APP_JSON" ;;
    'containerapp revision list')
      if grep -q '^containerapp update ' "$COMMAND_LOG"; then
        printf '%s\n' "$NEW_REVISIONS"
      else
        printf '%s\n' "$OLD_REVISIONS"
      fi ;;
    'containerapp replica list')
      case "$SCENARIO" in
        stuck) printf '[{"name":"still-running"}]\n' ;;
        malformed) printf 'null\n' ;;
        cli-error) return 1 ;;
        *) printf '[]\n' ;;
      esac ;;
    'containerapp update --name') printf 'new\n' ;;
    'containerapp job list') printf '%s\n' "$JOBS_JSON" ;;
    'containerapp job update') if [[ "$SCENARIO" == scheduler-update-failure ]]; then return 1; fi ;;
    'containerapp revision activate') echo 'RevisionAlreadyInRequestedState: new is already active.' >&2; return 1 ;;
    'containerapp revision deactivate'|'containerapp ingress traffic') ;;
    *) echo "Unexpected Azure command: $*" >&2; return 1 ;;
  esac
}
curl() {
  printf 'curl %s\n' "$*" >> "$COMMAND_LOG"
  if [[ "$SCENARIO" == cold-start && $(grep -c '^curl ' "$COMMAND_LOG") -eq 1 ]]; then return 1; fi
}
sleep() { :; }
docker() {
  [[ "$*" == "buildx imagetools inspect $IMAGE --format {{json .Image}}" ]] || return 1
  case "$SCENARIO" in
    old-infra) printf '%s\n' '{"config":{"Labels":{"io.eklee.home-maintenance.minimum-infra-revision":"2"}}}' ;;
    no-image-metadata) printf '%s\n' '{"config":{}}' ;;
    *) printf '%s\n' '{"config":{"Labels":{"io.eklee.home-maintenance.minimum-infra-revision":"1"}}}' ;;
  esac
}
export -f az curl docker sleep

run_case() {
  export SCENARIO="$1"
  : > "$COMMAND_LOG"
  if bash .github/scripts/deploy-container-app.sh > "$test_directory/output" 2>&1; then
    [[ "$2" == success ]] || { cat "$test_directory/output"; echo "Unexpected success: $1" >&2; exit 1; }
    grep -q '^containerapp revision deactivate .*old-active' "$COMMAND_LOG"
    grep -q '^containerapp replica list .*old-active' "$COMMAND_LOG"
    grep -q '^containerapp replica list .*old-inactive' "$COMMAND_LOG"
    grep -q '^containerapp update .*--container-name home-maintenance .*--image ghcr.io/' "$COMMAND_LOG"
    grep -q -- "--min-replicas $(jq -r '.properties.template.scale.minReplicas' <<< "$APP_JSON") --max-replicas 1" "$COMMAND_LOG"
    grep -q '^containerapp ingress traffic set .*--revision-weight new=100' "$COMMAND_LOG"
    grep -q '^curl .*https://hm-test.example.com/api/health' "$COMMAND_LOG"
    awk '/^curl / {woken=1} /^containerapp revision list / && updated && !woken {exit 1} /^containerapp update / {updated=1}' "$COMMAND_LOG"
    awk '/^containerapp replica list .*old-inactive/ {stopped=1} /^containerapp update / {if (!stopped) exit 1}' "$COMMAND_LOG"
    grep -q -- "--set-env-vars DEV_MODE=${DEV_MODE-false} --revision-suffix" "$COMMAND_LOG"
    if grep -q -- '--remove-env-vars\|--replace-env-vars' "$COMMAND_LOG"; then echo 'Deployment changed provisioned environment settings.' >&2; exit 1; fi
  else
    [[ "$2" == failure ]] || { cat "$test_directory/output"; echo "Unexpected failure: $1" >&2; exit 1; }
    if [[ "$1" == scheduler-update-failure ]]; then
      grep -q '^containerapp job update ' "$COMMAND_LOG"
    elif grep -q '^containerapp update ' "$COMMAND_LOG"; then echo "Unsafe update: $1" >&2; exit 1; fi
  fi
  echo "PASS deployment: $1"
}

unset DEV_MODE
run_case healthy success
for scenario in untagged bad-infra-tag group-forbidden old-infra no-image-metadata; do
  run_case "$scenario" failure
  ! grep -Eq '^containerapp (revision deactivate|update|job update) ' "$COMMAND_LOG" || exit 1
done
if grep -q '^containerapp job ' "$COMMAND_LOG"; then echo 'Disabled reminders touched a scheduler.' >&2; exit 1; fi
saved_app="$APP_JSON"
APP_JSON=$(jq '.properties.template.containers[0].env = [{name:"EmailReminders__Enabled",value:"true"}]' <<< "$saved_app")
run_case scheduler success
grep -q "^containerapp job update --name hm-test-scheduler --resource-group hm-test-rg --container-name scheduler --image $IMAGE --output none$" "$COMMAND_LOG"
awk '/^curl / {healthy=1} /^containerapp job update / {if (!healthy) exit 1}' "$COMMAND_LOG"
run_case scheduler-update-failure failure
saved_jobs="$JOBS_JSON"
JOBS_JSON='[]'
run_case missing-scheduler failure
JOBS_JSON=$(jq '.[0].properties.template.containers[0].env[0].value = "other.example.com"' <<< "$saved_jobs")
run_case wrong-scheduler-host failure
JOBS_JSON=$(jq '. + .' <<< "$saved_jobs")
run_case duplicate-scheduler failure
JOBS_JSON=$(jq '.[0].properties.template.containers[0].args = ["/wrong-script.sh"]' <<< "$saved_jobs")
run_case wrong-scheduler-launcher failure
JOBS_JSON="$saved_jobs"
APP_JSON="$saved_app"
export DEV_MODE=true
run_case dev-mode success
export DEV_MODE=invalid
run_case invalid-dev-mode failure
[[ ! -s "$COMMAND_LOG" ]]
export DEV_MODE=false
saved_app="$APP_JSON"
APP_JSON=$(jq '.properties.template.scale.minReplicas = 0' <<< "$saved_app")
run_case scale-to-zero success
run_case cold-start success
[[ $(grep -c '^curl ' "$COMMAND_LOG") -ge 2 ]]
APP_JSON="$saved_app"
run_case stuck failure
run_case malformed failure
run_case cli-error failure
saved_app="$APP_JSON"
APP_JSON=$(jq '.properties.template.scale.maxReplicas = 2' <<< "$saved_app")
run_case wrong-scale failure
APP_JSON=$(jq '.properties.template.scale.minReplicas = 2' <<< "$saved_app")
run_case wrong-minimum failure
APP_JSON=$(jq '.properties.template.volumes = []' <<< "$saved_app")
run_case missing-mount failure
APP_JSON="$saved_app"
saved_revisions="$OLD_REVISIONS"
OLD_REVISIONS=null
run_case invalid-revisions failure
OLD_REVISIONS="$saved_revisions"
APP_URL=https://wrong.example.com
run_case wrong-url failure
APP_URL=https://hm-test.example.com
IMAGE=ghcr.io/example/eklee-home-maintenance:latest
run_case mutable-image failure

[[ $(REF_NAME=main bash .github/scripts/resolve-image-tag.sh) == latest ]]
first_tag=$(REF_NAME=feature/a-b bash .github/scripts/resolve-image-tag.sh)
second_tag=$(REF_NAME=feature/a/b bash .github/scripts/resolve-image-tag.sh)
[[ "$first_tag" != "$second_tag" && "$first_tag" == branch-* ]]
release_tag=$(REF_NAME=release/1.2.3 bash .github/scripts/resolve-image-tag.sh)
[[ "$release_tag" == release-1.2.3-* ]]
long_ref=$(printf 'feature/%0300d' 1)
long_tag=$(REF_NAME="$long_ref" bash .github/scripts/resolve-image-tag.sh)
[[ ${#long_tag} -le 128 ]]
echo 'PASS image tags: main, release, collision resistance, bounded length'

export DEV_CONTAINER_APP_NAME=dev-app RELEASE_CONTAINER_APP_NAME=release-app BRANCH_CONTAINER_APP_NAME=branch-app
[[ $(BRANCH_NAME=main bash .github/scripts/resolve-container-app-name.sh) == dev-app ]]
[[ $(BRANCH_NAME=release/1.2.3 bash .github/scripts/resolve-container-app-name.sh) == release-app ]]
[[ $(BRANCH_NAME=feature/example bash .github/scripts/resolve-container-app-name.sh) == branch-app ]]
echo 'PASS container app routing: main, release, branch'