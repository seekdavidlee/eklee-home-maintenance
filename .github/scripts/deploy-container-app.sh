#!/usr/bin/env bash
set -euo pipefail

: "${RESOURCE_GROUP:?RESOURCE_GROUP is required}"
: "${CONTAINER_APP_NAME:?CONTAINER_APP_NAME is required}"
: "${APP_URL:?APP_URL is required}"
: "${IMAGE:?IMAGE is required}"
: "${GITHUB_RUN_ID:?GITHUB_RUN_ID is required}"
: "${GITHUB_RUN_ATTEMPT:?GITHUB_RUN_ATTEMPT is required}"
dev_mode=${DEV_MODE-false}
[[ "$dev_mode" == true || "$dev_mode" == false ]] || { echo '::error::Expected DEV_MODE to be true or false.'; exit 1; }
[[ "$IMAGE" =~ ^ghcr\.io/[a-z0-9._/-]+@sha256:[a-f0-9]{64}$ ]] || { echo '::error::Expected a GHCR image digest.'; exit 1; }
[[ "$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT" =~ ^[0-9]+-[0-9]+$ ]] || { echo '::error::Invalid workflow run identifiers.'; exit 1; }

if ! group=$(az group show --name "$RESOURCE_GROUP" -o json); then
  echo '::error::Could not read the resource group. Check the Azure deployment identity and its permissions.'
  exit 1
fi
infra_revision=$(jq -r '.tags.infraRevision // empty' <<< "$group")
[[ "$infra_revision" =~ ^[1-9][0-9]{0,8}$ ]] || { echo '::error::Missing or invalid infraRevision tag. Run full maintainer setup before deploying images.'; exit 1; }
if ! minimum_revision=$(docker buildx imagetools inspect "$IMAGE" --format '{{json .Image}}' | jq -er '.config.Labels["io.eklee.home-maintenance.minimum-infra-revision"]'); then
  echo '::error::Could not verify the target image infrastructure requirement. Check GHCR access and image metadata.'
  exit 1
fi
[[ "$minimum_revision" =~ ^[1-9][0-9]{0,8}$ ]] || { echo '::error::Invalid infrastructure requirement on the target image.'; exit 1; }
if (( infra_revision < minimum_revision )); then
  echo "::error::Image requires infrastructure revision $minimum_revision; deployed revision is $infra_revision. Run full maintainer setup."
  exit 1
fi

app=$(az containerapp show --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" -o json)
host=$(jq -r '.properties.configuration.ingress.fqdn' <<< "$app")
[[ "$APP_URL" == "https://$host" && "$host" != null ]] || { echo '::error::APP_URL does not match the provisioned app.'; exit 1; }
jq -e '
  .properties.configuration.activeRevisionsMode == "Multiple" and
  (.properties.template.scale.minReplicas == 0 or .properties.template.scale.minReplicas == 1) and
  .properties.template.scale.maxReplicas == 1 and
  any(.properties.template.containers[];
    .name == "home-maintenance" and
    any(.volumeMounts[]?; .mountPath == "/data" and .volumeName == "sqlite")) and
  any(.properties.template.volumes[]?; .name == "sqlite" and .storageType == "AzureFile")
' <<< "$app" >/dev/null || { echo '::error::App does not match the provisioned single-writer storage contract.'; exit 1; }
min_replicas=$(jq -r '.properties.template.scale.minReplicas' <<< "$app")

scheduler_name=''
if jq -e 'any(.properties.template.containers[]; .name == "home-maintenance" and any(.env[]?; .name == "EmailReminders__Enabled" and .value == "true"))' <<< "$app" >/dev/null; then
  jobs=$(az containerapp job list --resource-group "$RESOURCE_GROUP" -o json)
  scheduler_name=$(jq -er --arg host "$host" '
    [.[] | select(any(.properties.template.containers[]?;
      .name == "scheduler" and any(.env[]?; .name == "SCHEDULER_API_HOST" and .value == $host)))] |
    if length == 1 and .[0].properties.configuration.triggerType == "Schedule" and
      any(.[0].properties.template.containers[];
        .name == "scheduler" and .command == ["/bin/sh"] and .args == ["/app/invoke-scheduled-jobs.sh"])
    then .[0].name else error("Expected one provisioned scheduler for the app") end
  ' <<< "$jobs") || { echo '::error::Reminder scheduler does not match the app; refusing deployment.'; exit 1; }
fi

revisions=$(az containerapp revision list --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" -o json)
jq -e 'type == "array" and all(.[]; (.name | type) == "string" and (.properties.active | type) == "boolean")' <<< "$revisions" >/dev/null || { echo '::error::Invalid revision list.'; exit 1; }
while IFS= read -r revision; do
  [[ -z "$revision" ]] && continue
  az containerapp revision deactivate --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" --revision "$revision" --output none
done < <(jq -r '.[] | select(.properties.active == true) | .name' <<< "$revisions")

for attempt in $(seq 1 60); do
  stopped=true
  while IFS= read -r revision; do
    [[ -z "$revision" ]] && continue
    replicas=$(az containerapp replica list --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" --revision "$revision" -o json)
    jq -e 'type == "array"' <<< "$replicas" >/dev/null || { echo '::error::Invalid replica list; refusing deployment.'; exit 1; }
    if [[ $(jq 'length' <<< "$replicas") != 0 ]]; then stopped=false; fi
  done < <(jq -r '.[].name' <<< "$revisions")
  if [[ "$stopped" == true ]]; then break; fi
  if [[ "$attempt" == 60 ]]; then echo '::error::Old replicas have not stopped; refusing to start another SQLite writer.'; exit 1; fi
  sleep 5
done

revision=$(az containerapp update --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" \
  --container-name home-maintenance --image "$IMAGE" \
  --set-env-vars "DEV_MODE=$dev_mode" \
  --revision-suffix "ci-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}" \
  --min-replicas "$min_replicas" --max-replicas 1 --query properties.latestRevisionName -o tsv)
[[ -n "$revision" && "$revision" != None ]] || { echo '::error::Update returned no revision; app may be offline.'; exit 1; }
az containerapp ingress traffic set --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" --revision-weight "$revision=100" --output none

for attempt in $(seq 1 48); do
  healthy=false
  if curl --fail --silent --show-error --connect-timeout 5 --max-time 15 "$APP_URL/api/health" >/dev/null; then healthy=true; fi
  revisions=$(az containerapp revision list --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" -o json)
  app=$(az containerapp show --name "$CONTAINER_APP_NAME" --resource-group "$RESOURCE_GROUP" -o json)
  if jq -e --arg revision "$revision" --arg image "$IMAGE" '
      [.[] | select(.properties.active == true)] as $active |
      ($active | length) == 1 and
      $active[0].name == $revision and
      $active[0].properties.healthState == "Healthy" and
      $active[0].properties.provisioningState == "Provisioned" and
      any($active[0].properties.template.containers[]; .name == "home-maintenance" and .image == $image)
    ' <<< "$revisions" >/dev/null &&
    jq -e --arg revision "$revision" '
      .properties.latestReadyRevisionName == $revision and
      ([.properties.configuration.ingress.traffic[]? | select(.revisionName == $revision) | .weight] | add) == 100
    ' <<< "$app" >/dev/null && [[ "$healthy" == true ]]; then
    if [[ -n "$scheduler_name" ]]; then
      az containerapp job update --name "$scheduler_name" --resource-group "$RESOURCE_GROUP" \
        --container-name scheduler --image "$IMAGE" --output none
    fi
    echo "Deployed $IMAGE to $APP_URL with one active revision."
    exit 0
  fi
  sleep 10
done
echo '::error::New revision did not become healthy; app may be offline. Inspect the deployment before retrying.'
exit 1