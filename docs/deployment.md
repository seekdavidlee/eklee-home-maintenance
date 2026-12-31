---
title: Deployment
description: Docker preview automation and legacy manual Azure setup with persistent SQLite storage
---

## Setup Paths

Use [Docker previews](#docker-previews) for automated deployments. Azure
Container Apps deployment from GitHub Actions is retired; existing Azure
installations are not removed and can still be managed manually.

The setup follows the profile, azd, Entra registration, and GitHub OIDC patterns in
[eklee-keyvault](https://github.com/seekdavidlee/eklee-keyvault).
Run [Setup.ps1](../Setup.ps1) as a consumer, or
[Setup-Maintainer.ps1](../Deployment/Setup-Maintainer.ps1) for a dedicated non-production
maintainer environment. Full setup uses [azure.yaml](../azure.yaml) and `azd up`;
consumer version-only updates skip infrastructure provisioning.
The consumer entry point is `Setup.ps1`, not `Setip.ps1`.

Consumer environments have one Container App and its own file share. The
default consumer setup needs no Key Vault or scheduled jobs. The configured
object ID remains the sole app Admin, and other users require approval.

## Prerequisites

- PowerShell 7.4+, Azure CLI, Azure Developer CLI, and an Azure subscription
- Git and a checkout with a canonical GitHub HTTPS or SSH `origin`
- Permission to create resource groups and resources and manage Entra applications
- Permission to assign storage-account roles for full setup, such as Owner or
  Role Based Access Control Administrator at the relevant scope
- GitHub CLI authenticated to the intended repository for maintainer setup
- Permission to configure GitHub environments and assign resource-group roles for maintainer setup
- A public Linux amd64 application image in GHCR, pinned by its SHA-256 digest,
  or Docker and GHCR package write access to publish the initial image

Azure public cloud is required by the current MSAL and API authority validation.
Setup signs Azure CLI and azd into the specified tenant. Neither script stores
credentials or asks for client secrets. Consumers do not need Node, .NET, Docker,
or GitHub CLI when deploying a published image.

After provisioning, consumer full setup and maintainer setup grant the signed-in
Azure CLI user `Reader` and `Storage File Data Privileged Contributor` on the
application storage account only. The latter permits reading, writing, and deleting
Azure Files data over REST with Entra authorization, including overriding file
permissions. It does not configure identity-based SMB mounting. The recipient is
the user running setup, not the profile's `allowedUserObjectId`.

Setup reuses existing assignments and verifies newly created assignments. Missing
role-assignment permissions stop setup with guidance; rerun full setup after an
administrator grants the required permission. Data access can take several minutes
to propagate. Version-only updates do not change storage RBAC.

## Publish An Image

When no stable release exists, consumer setup offers to build and push the
initial image with tag `0.1`. Start Docker and authenticate it to GHCR with
package write access before choosing this option. Setup uses the checkout's
GitHub `origin` for the package path and asks for confirmation before pushing;
the push can replace an existing `0.1` tag. Setup checks the public digest after
the push. If the check fails, verify that the package is public in GitHub and
that GHCR is reachable, then retry. This does not create a GitHub Release. If an
image already exists, choose the manual tag option instead.

You can also publish [Dockerfile](../Dockerfile) manually. With Docker and GHCR
authentication already configured, replace the owner and version:

```powershell
$infraRevision = (Get-Content Deployment/infra-revision.txt -Raw).Trim()
docker build --platform linux/amd64 --target runtime --build-arg "INFRA_REVISION=$infraRevision" `
  --build-arg 'APP_VERSION=<version>' -t ghcr.io/<owner>/eklee-home-maintenance:<version> .
docker push ghcr.io/<owner>/eklee-home-maintenance:<version>
docker buildx imagetools inspect ghcr.io/<owner>/eklee-home-maintenance:<version>
```

Make the package public. Consumer setup lists the five recent stable GitHub
releases or accepts a manual image tag, then resolves the GHCR manifest digest.
The package path comes from the checkout's GitHub `origin`; no Key Vault image
or arbitrary registry is used. Maintainer setup resolves the latest stable
release automatically. Building requires Node 24 and .NET 10 inside the
build stages; the frontend uses the repository's lockfile and npm registry.
The image serves the SPA and proxies `/api` to the API. Browser configuration is
generated as JSON from public container environment variables at startup and
validated before MSAL initializes. Local Vite builds retain build-time settings.

## Container HTTP And HTTPS

Kestrel serves the SPA, `/config.json`, and `/api` from one origin. The image
listens on HTTP port `8080` by default, without a certificate or an application
HTTPS redirect. Keep the persistent `/data` mount and the SQLite DELETE journal
mode in every hosting mode. Use `GET /api/health` for anonymous readiness checks.
Set `AllowedHosts` to the public hostname without its scheme or port.

Azure Container Apps terminates public HTTPS and forwards requests to port
`8080`. Keep insecure ingress disabled. On the Container Apps target port,
Kestrel uses the platform-supplied `X-Forwarded-Proto` only to emit HSTS. Azure
ingress overwrites that header. Do not expose the target listener outside the
ingress or set the platform's `CONTAINER_APP_*` variables on standalone
containers. The app does not rewrite the request scheme or trust forwarded
hosts or client addresses. Caddy deployments set HSTS in the HTTPS site blocks
instead. Reload existing Caddy configurations with the updated
[Caddy template](../Docker/Caddyfile.example) when upgrading the image.

For standalone HTTPS, publish container port `8443`, mount a PKCS#12 (`.pfx`)
certificate read-only, and supply these settings to the container:

| Setting | Value |
|---------|-------|
| `ASPNETCORE_HTTPS_PORTS` | `8443` |
| `ASPNETCORE_Kestrel__Certificates__Default__Path` | Mounted path, such as `/certs/site.pfx`, readable by the container's `app` user |
| `ASPNETCORE_Kestrel__Certificates__Default__Password` | Certificate password from protected runtime configuration |
| `VITE_AZURE_AD_REDIRECT_URI` | Exact public origin, for example `https://maintenance.example.com:8443` |

Use a certificate trusted by clients and valid for the public hostname. Keep
the certificate and password outside the image and source control. Register the
same origin, including the nondefault port, as a **Single-page application**
redirect URI in the Entra SPA registration. Keep `/api` on that same origin.
Kestrel emits HSTS on direct HTTPS responses. Do not publish `8080` publicly in
this mode; it remains available for internal HTTP probes and does not redirect.

The former in-container proxy's 225-second read timeout no longer applies.
[Azure Container Apps HTTP ingress](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview#http)
still limits requests to 240 seconds. The Caddy template does not set an upstream
response-header timeout; limits configured on Caddy, other proxies, and clients
still apply. After an ingress timeout on a job trigger or backup operation,
check job history or backup state before retrying. A timeout does not confirm
that the operation failed.

## Consumer Setup

Run from the repository root:

```powershell
./Setup.ps1
```

The process mirrors the reference script:

1. Choose full setup, version-only update, or quit.
2. For full setup, collect one or more tenant/subscription targets on first run.
3. Select a saved target, add another, or quit.
4. Reconcile missing resource group, registration, and allowed-user settings.
5. Align Azure CLI and azd authentication, reusing a matching signed-in account.
6. Select or create the azd environment, then choose a release or manual image tag.
7. Resolve that public GHCR image to a digest, display the target, and confirm `azd up`.

Consumer targets are saved under `$HOME/.eklee-home-maintenance/setup.json` in a
catalog. You no longer need to create this file before running setup. Example:

```json
{
  "version": 1,
  "targets": [
    {
      "displayName": "Home",
      "purpose": "consumer",
      "tenantId": "<tenant-guid>",
      "subscriptionId": "<subscription-guid>",
      "environmentName": "home-consumer",
      "location": "eastus",
      "prefix": "hmhome",
      "resourceGroupName": "hmhome-rg",
      "appRegistrationName": "hmhome-apphm",
      "allowedUserObjectId": "<allowed-user-object-guid-in-this-tenant>"
    }
  ]
}
```

```powershell
./Setup.ps1 -WhatIf
./Setup.ps1
```

For full setup, `-WhatIf` still presents the menus and validates the selected
target, but does not save profiles, sign in, prepare azd, resolve an image, or
create resources. Version-only `-WhatIf` reads and selects an existing azd
environment and validates its app, but does not resolve or change the image.
`-ProfilePath` selects a different catalog. An earlier single-consumer-target
profile is read as one catalog entry and migrated on a non-dry-run full setup.

Private networking is not implemented; enabled private-network settings are rejected.
Use a new resource group; setup refuses groups without matching ownership tags.
Do not change an existing environment's tenant, resource group, prefix, or
registration name to repurpose it.

## Email Reminders

Run full consumer setup with the opt-in flag and select an image that includes
email reminders. Setup never asks for an SMTP username or secret.

```powershell
./Setup.ps1 -EnableEmailReminders
```

Full setup prompts for a reminder job cadence of 1, 3, 6, or 12 hours and saves
`reminderCadenceHours` in the selected consumer target. Reruns show the saved
choice as the default. Older profiles default to 1 hour; disabled consumer
reminders do not prompt for a cadence. Version-only updates leave it unchanged.

| Interval | UTC schedule |
|----------|--------------|
| 1 hour | `0 * * * *` |
| 3 hours | `0 */3 * * *` |
| 6 hours | `0 */6 * * *` |
| 12 hours | `0 */12 * * *` |

Opt-in creates an Azure Container Apps Job, a scheduler managed identity, and a separate API identity with read access to the
SMTP encryption key in a dedicated Key Vault. Setup also adds the application-only
`Jobs.Invoke` role to the API registration and assigns it to the scheduler only.
The person running setup needs permission to manage the API registration, grant
application role assignments in Microsoft Entra, manage the Azure resources, and
list and set secrets in the dedicated vault. Managed identity role changes can
take time to propagate. Do not manually replace the vault key if you need to
retain access to stored SMTP credentials. Back up and recover the database and
its corresponding vault key together.

Omit the flag for a new deployment with no reminder resources. On an existing
consumer environment, full setup without the flag removes the scheduler and
disables the API and UI feature. It preserves the database, Key Vault, and
identities for re-enabling. A version-only update leaves the selected mode and
infrastructure unchanged but updates an enabled scheduler to the same image as
the app. Use full setup to change the reminder mode.

Full [maintainer setup](../Deployment/Setup-Maintainer.ps1) enables reminders by
default for main/dev, release, and branch. Full setup stores one
`reminderCadenceHours` value in the maintainer profile and applies it to all three
jobs. Reruns show the saved choice; older profiles default to 1 hour. Each app has
its own job, scheduler identity, encryption vault, and SMTP settings. Each job calls only
its matching app. Rerun full maintainer setup with an image that includes the
scheduler launcher to add these resources to an existing environment. The
`-E2eOnly` mode does not provision schedulers.

### Configure SMTP

Choose an SMTP provider that supports authenticated SMTP with STARTTLS, and
configure a verified sender and SMTP credentials with that provider. Keep the
credential separate from the maintenance API and scheduler identities. The app
requires STARTTLS; implicit TLS is not supported. The port defaults to `587`.
Setup does not create an SMTP provider. The deployed app must be able to reach
the configured server and TCP port. Only trusted administrators should configure
the server because the app connects to the specified host.

Sign in as the maintenance Admin. Open **Settings > SMTP settings**, enter the
provider SMTP server hostname or IP address, username, server port, sender, up to
five recipients, and secret,
then save. All configured recipients get reminders, independent of who created the activity. To rotate
the secret, create a replacement with the provider, save it from **SMTP settings**,
confirm delivery, and then revoke the old provider credential. Leaving the secret
blank preserves it.

If your deployment applied any pre-release reminder migrations, back up the
database and follow the [rollback procedure](api.md#persistence-and-structure)
with the older application before deploying this version. The rollback deletes
SMTP settings and credentials, reminders, delivery records, and job history.
After upgrading, reconfigure SMTP and recreate the reminders.

### In-Container Scheduler

For a web Docker deployment without an external scheduler, run one continuously
running web container with a persistent `/data` mount writable by the image's
`app` user. Set `ConnectionStrings__HomeMaintenance=Data Source=/data/home-maintenance.db;Foreign Keys=True`
and `EmailReminders__Enabled=true`. Supply the SMTP encryption key through
[secure configuration](api.md#email-reminders-and-jobs), and configure
[Entra sign-in](api.md#entra-authorization) for the API and browser. No scheduler
identity or separate scheduler container is needed. Keep the same database and
encryption key across restarts.

Configure SMTP and a reminder, then open **Settings > Jobs > Scheduler settings**
as the Admin. Select **Edit**, turn on **In-container scheduler**, and select
**Save**. The worker waits five minutes before its first check and between
checks unless a different interval is saved in the dialog.
Saving the interval replaces the pending wait without restarting the app; the
saved interval also applies after a restart. An enabled check runs the same
delivery and retry logic as the external job. A check blocked by an active run
or restore is skipped until the next check. The interval does not change manual
runs or the external Azure job schedule. The scheduler cannot run while
the web container is stopped or scaled to zero; use the external scheduler if
the web app is not continuously running. Use only one active web replica or
revision with this mode enabled.

### Switch Scheduler Modes

- **External to in-container:** Stop future external invocations first and wait
  for any in-flight execution to finish in **Jobs**. Leave `EmailReminders__Enabled`
  on, then enable and save **In-container scheduler**. Full Azure setup with reminders
  enabled provisions the external schedule, so check it after setup reruns.
- **In-container to external:** Turn the switch off and save, wait for any active
  execution to finish, then start the external schedule. Turning the switch off
  does not cancel an active delivery. Recheck the switch after database recovery
  because a restored database can carry a different setting.

External requests are rejected while the switch is on. The API also rejects
overlapping executions in the same web process, including manual requests.
Keep the same SQLite database during a handoff: its delivery claims prevent an
already-sent reminder from being sent again. Manual triggers remain available
in either mode when no job or restore is in progress.

### Web-Only Docker Smoke Check

Build the [runtime image](../Dockerfile) and start only that web container with
the configuration above, a disposable persistent data mount, and a test SMTP
recipient. Do not start the external job or call `/api/jobs/scheduled`.

1. Sign in as Admin and confirm the switch is off on a fresh database. Configure
  SMTP and an offset-`0` reminder for the current local hour on an activity due today.
2. Enable the switch without restarting. Refresh **Jobs** after the next tick
  and confirm a `Scheduled` execution succeeded and the test inbox received one email.
3. Restart the same container with the same mount and key. Confirm the switch
  stays on and the next tick does not send a duplicate.
4. Turn the switch off, note the latest scheduled execution, and wait through
  another five-minute tick. Confirm there is no new scheduled row, then use
  **Trigger now** and confirm that a `Manual` row appears.

### Deployment Smoke Check

Use an approved test environment and a published image that contains this feature.

For maintainer setup, run `./Deployment/Test-ReminderDeployment.ps1` to verify
all three app-to-job mappings. After the jobs run, add `-RequireSchedulerSuccess`
and check **Settings > Jobs** on each app. Before SMTP is configured, each page
should show its own scheduled execution skipped with `SMTP is not configured.`.
The check also requires the scheduler and its app to use the same image.

For consumer setup:

1. Run full setup without the flag. Run `./Deployment/Test-ReminderDeployment.ps1`.
  Verify that the Admin can open **Settings > Users**, but that **Jobs** and
  **SMTP settings** are not available.
2. Run full setup with the flag on a fresh test database. Before configuring SMTP,
  wait for the next scheduled run, then run
  `./Deployment/Test-ReminderDeployment.ps1 -RequireSchedulerSuccess`.
  Check **Settings > Jobs** for a `Scheduled` execution with `Skipped` and the outcome
  `SMTP is not configured.`. Check that **Trigger now** records a `Manual` skip.
3. Save provider credentials and a test recipient in **Settings > SMTP settings**. Create a scheduled
  activity with a due date today in the chosen zone. Save an offset-`0` reminder
  for the current local hour and select **Trigger now** under **Settings > Jobs**. Verify that a single HTML
  email arrives. Rerun during the same hour to check for no duplicate delivery.
4. Save a non-secret setting with the secret field blank. Then rotate the provider
  secret and verify with a separate due reminder. The UI must not prefill the secret;
  API responses and Jobs history must not contain it.

### Delivery Troubleshooting

A sent one-time reminder is not eligible for future due dates. A sent recurring
reminder becomes eligible when a completion advances the due date, but the job
still waits for its configured send window. The recurrence upgrade requires no
SMTP changes; see [migration details](api.md#persistence-and-structure).

If the Container Apps Job logs report that `/app/invoke-scheduled-jobs.sh` is
missing, check the job image. Older image-only deployments could leave the job
on an image from before the launcher was added. Update that job to its matching
app's current immutable image, which must include the scheduler launcher:

```powershell
$resourceGroup = '<resource-group>'
$appName = '<matching-container-app>'
$jobName = '<matching-scheduler-job>'
$image = az containerapp show --name $appName --resource-group $resourceGroup --query "properties.template.containers[?name=='home-maintenance'].image | [0]" --output tsv
if ($LASTEXITCODE -ne 0 -or $image -notmatch '^ghcr\.io/[a-z0-9._/-]+@sha256:[a-f0-9]{64}$') { throw 'Expected the matching app image digest.' }
az containerapp job update --name $jobName --resource-group $resourceGroup --container-name scheduler --image $image --output none
if ($LASTEXITCODE -ne 0) { throw 'Scheduler image update failed.' }
```

Select the correct Azure subscription first. Wait for the next scheduled run and
rerun the deployment smoke check with `-RequireSchedulerSuccess`.

Start with **Settings > Jobs**. An SMTP configuration skip means that saved credentials
are missing or cannot be decrypted. A delivery failure means the API attempted
delivery. Check the provider credential, verified sender, and outbound TCP 587.
API warning logs contain a reminder identifier, SMTP status code when available,
and exception details, including inner exceptions and stack traces. In Application
Insights, find the warning trace `Reminder ... delivery failed` and its `Details`
field. Saved SMTP secrets, usernames, server values, and sender and recipient
addresses are replaced with `[REDACTED]`. No email body is added to the log.
Provider messages can contain other sensitive values, so review logs before
sharing them and restrict telemetry access. Job responses and history retain
sanitized outcomes without exception details.

Delivery is best effort, not exactly once. SQLite claims each reminder and due
date before sending, including when manual and scheduled triggers overlap. The
configured local send time is the earliest eligible time; a scheduled run can
deliver up to one cadence later. A first attempt must occur less than 12 hours
after that time, so extended outages can miss a reminder. An explicit temporary
SMTP rejection can be retried at most twice, no more than once per UTC hour,
and only less than 36 hours after the configured send time. Retries occur on
subsequent scheduled or manual runs. Recipient-specific failures are not retried.
A timeout, connection loss, or API restart after claiming may leave delivery
uncertain, so the API does not automatically resend in those cases. The dispatcher cancels runs after three and a half minutes;
a process interruption can still leave a job marked `Running`.

## Custom Domain

Custom subdomains use an Azure Container Apps managed certificate and CNAME
validation. Domain and DNS setup is a one-time activity; setup does not create
public DNS records or intend to redirect an established domain to another app.
Verify that DNS points to the intended environment when establishing the domain.
After provisioning, setup skips domain repair when the custom domain returns a
healthy API response over HTTPS with a valid certificate. This health check does
not verify which app serves the domain, so verify DNS manually if routing is in
doubt. Otherwise, setup checks the Azure binding and
attempts to add a missing hostname. If that fails, check the Azure error and
the displayed TXT and CNAME records, correct the issue, and press Enter to retry.
Add missing records at your DNS provider and allow time for public DNS
propagation. An unattended run stops with the record values instead of waiting
for input. Rerun setup after correcting the issue.

For an existing deployment, you can also get the values for the selected
subscription and resource group:

```powershell
az containerapp show --name <container-app-name> --resource-group <resource-group> --query properties.configuration.ingress.fqdn -o tsv
az containerapp show --name <container-app-name> --resource-group <resource-group> --query properties.customDomainVerificationId -o tsv
```

For `home.example.com`, create a CNAME record named `home` pointing to the
Container App FQDN and a TXT record named `asuid.home` containing the
verification ID. Use the record-name format required by your DNS provider, and
wait for public DNS propagation. Apex domains are not supported by this CNAME flow.

Set `customDomainName` to `home.example.com` in the selected consumer target in
`~/.eklee-home-maintenance/setup.json`, then run full setup again. New consumer
targets can also provide the hostname at the prompt. Maintainer setup prompts
for three distinct hostnames as described below. Provisioning adds each hostname,
binds the managed certificate, and
registers the HTTPS redirect. Before binding, setup checks certificates for the
domain, reuses a succeeded certificate, or waits up to 20 minutes for an existing
pending request. Failed historical certificates do not prevent reuse of a ready
or pending request. If all matching requests have failed, setup stops for you to
investigate rather than creating duplicate requests. A failed initial bind also
rechecks Azure for a newly created request before giving up.

If provisioning succeeded but certificate setup failed, correct any DNS problems
and resume only the post-provision hook from the repository root:

```powershell
azd env select <environment-name>
./Deployment/After-Provision.ps1
```

This reuses the pending certificate and
completes hostname binding and Entra redirect registration without stopping the
app or reprovisioning infrastructure. Run it interactively if hostname
registration needs a retry. Do not delete an in-progress request or
start overlapping setup runs to work around certificate issuance delays.
Deployments interrupt service while the old SQLite writer stops.

Changing or clearing the profile value does not remove old Container App hostname
bindings, certificates, DNS records, or Entra redirect URIs. Remove obsolete
configuration separately after verifying that it is no longer needed.

The default registration name is `<prefix>-apphm`; existing profiles keep their
configured name. Setup creates or reuses uniquely named `<appRegistrationName>-api` and `-spa`
single-tenant registrations, exposes `access_as_user`, requests v2 access tokens,
and preauthorizes the SPA for that scope. The API audience is the API client ID;
the requested scope is `api://<api-client-id>/access_as_user`. It appends the
generated HTTPS origin to SPA redirects without removing existing redirects.
Tenant consent policies may still require administrator approval.

The allowed object ID must belong to the intended human Admin in that tenant.
Other users require a delegated token and Admin approval. Tenant consent and
enterprise application assignment requirements can prevent a requester from
signing in before the app can accept a request; see [frontend setup](frontend.md#public-configuration).
No registration client secret is needed. Setup does not register localhost redirects; see
[frontend setup](frontend.md) for local development.

## Maintainer Profile

Maintainer setup prompts for missing profile values and saves one target object
in `$HOME/.eklee-home-maintenance/setup-dev.json`. Tenant and subscription
prompts default to the active Azure CLI account when available. If exactly one
consumer target matches that tenant and subscription, its location and allowed
user are offered as defaults. Otherwise, setup can use the signed-in user's
object ID for the selected tenant. Resource group and registration names default
to the entered prefix. Use distinct environment, prefix, resource group, and
registration values. Setup rejects values
that conflict with a saved consumer target. Never target consumer or production data. An existing
profile must be a single target object with `purpose` set to `maintainer`, not
the consumer catalog.

Each normal run uses GitHub's latest-release endpoint for the checkout's origin.
GitHub selects the most recent published, non-draft, non-prerelease release by
its release commit's creation time, not the highest version number. Its tag must
be bare `MAJOR.MINOR.PATCH`, and its matching GHCR package must be public. Setup
resolves the tag to a SHA-256 digest, reports the version and whether the digest
changed, and saves a changed digest in the profile before deployment. Lookup or
digest errors stop setup; check the release, package visibility, connectivity,
and GitHub API rate limits before retrying. No saved digest is used as a fallback.
`-WhatIf` prompts and validates without looking up an image, saving the profile,
or deploying resources. `-E2eOnly` does not look up an image.

Enter three distinct custom subdomains for `main`/dev, `release/*`, and all other
branches. They are saved as `customDevDomainName`, `customReleaseDomainName`,
and `customBranchDomainName`. An existing `customDomainName` is reused for dev.
To change a saved hostname, edit the corresponding profile property and rerun
setup. Add the displayed DNS records for each app when prompted.

Each target has its own Container App and SQLite file share. The existing
maintainer app and `sqlite` share remain the dev target; release and branch
start with empty databases. Full setup stops all three apps while replacing
their revisions. Release branches share one release target, and all other
non-main branches formerly shared one branch target under Azure CI.

```powershell
./Deployment/Setup-Maintainer.ps1 -GitHubRepository <owner>/<repository> -WhatIf
./Deployment/Setup-Maintainer.ps1 -GitHubRepository <owner>/<repository>
```

Maintainer setup also creates or reuses a separate deployment application and
service principal, grants Contributor only on the environment's resource group,
and verifies that assignment in the selected subscription before reporting success.
It binds `repo:<owner>/<repository>:environment:dev` to GitHub OIDC and configures
`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `RESOURCE_GROUP`,
`DEV_CONTAINER_APP_NAME`, `DEV_APP_URL`, `RELEASE_CONTAINER_APP_NAME`,
`RELEASE_APP_URL`, `BRANCH_CONTAINER_APP_NAME`, and `BRANCH_APP_URL` in the
GitHub `dev` environment. Configure
required reviewers and deployment branch restrictions yourself before use.

The final output identifies the deployment client ID and verified Azure scope.
If role creation or verification fails, check that your signed-in account can
assign roles on the resource group, allow for Azure RBAC propagation, and rerun
maintainer setup. Existing assignments are reused. Subscription-wide Contributor
is not required or granted. Maintainer setup also provisions the separate
[runner-local browser test identity](#runner-local-browser-tests), which has no
Azure resource permissions.

The Azure `dev` environment and deployment identity are legacy configuration
and no longer used by CI. Do not confuse them with the separate `runner-e2e`
environment or the Docker preview promotion environments.

## CI And Releases

[CI/CD](../.github/workflows/cicd.yml) runs on every branch push, including
documentation-only changes. It restores, builds, and tests the .NET solution,
runs frontend lint, Vitest, and the runtime-config build on Node 24, and runs
offline Docker reconciliation tests. Pull requests do not trigger this workflow.
Before merging, verify that the source commit's push checks passed. Push checks
do not test the proposed merge result, and fork pushes do not run this repository's
workflow.

Successful branch pushes publish Linux amd64 images to
`ghcr.io/<owner>/<repository>` using the existing collision-resistant branch and
release tags, `latest` for `main`, and a `sha-<full-commit-sha>` companion tag.
Each `main` run also publishes `run-<run-id>-<attempt>` so promotion uses the exact CI
run's image even if the commit is rebuilt later.
The [Docker preview workflow](#docker-previews) promotes tested digests to the
preview aliases; the server pulls them. CI does not deploy to Azure.
GHCR publication needs package write permission. Make the package public before
setup or deployment because the app pulls images anonymously.

Protect `main` with the separate
`release/promotion-policy` pull request check. Verify the source commit's push
checks before merging rather than relying on a pull-request-triggered CI run.

[Release validation](../.github/workflows/validate-release-promotion.yml) allows
only same-repository `release/MAJOR.MINOR.PATCH` pull requests into `main`.
After that merge passes CI,
[release promotion](../.github/workflows/release-promotion.yml) creates the Git
tag and GitHub Release and gives the tested image its semantic version tag.
It does not rebuild the image, and an existing version with a different commit
or digest fails rather than being overwritten. The Dockerfile does not consume
the reference repository's release-version build arguments.

[Merged branch cleanup](../.github/workflows/cleanup-container-app.yml) and
release promotion delete obsolete GHCR package versions only when all their tags
are the selected branch tag or commit companion tags. Versions carrying `latest`,
a semantic version, a CI run tag, or another branch tag are preserved. No workflow deletes
Container Apps or persisted SQLite data. GHCR deletion requires package admin
permission for the repository's token; verify package access if cleanup returns
403. Run-tagged and other shared versions need separate manual retention
management; automated cleanup deliberately favors preserving tested images.

[Issue resolution](../.github/workflows/resolve-merged-pr-issues.yml) runs trusted
default-branch code after a PR merges into `release/*`. It closes only explicit
same-repository issue-closing links and comments on the PR. Issue and pull-request
write permissions are required. Publish the workflow and its shared script
dependencies on the default branch before relying on this automation.

## Docker Previews

The [Docker Compose project](../Docker/compose.yaml) runs `dev`, `release`, and
one shared `branch` slot on a Linux amd64 Docker host. GitHub-hosted CI publishes
images; a user systemd timer checks for updates every five minutes. CI has no
host access, and no container mounts the Docker socket. This is separate from
Azure deployment and never updates the manually pinned production container.

### Configure Image Promotion

CI publishes `:preview-dev`, `:preview-release`, and `:preview-branch` to the
existing `ghcr.io/seekdavidlee/eklee-home-maintenance` package using the workflow's
built-in `GITHUB_TOKEN`. No custom GitHub environment, publisher token, or separate
package is needed. Preview tags share write permissions with other image tags in
this package, so restrict repository and package write access to trusted
maintainers. Preview promotion does not modify version tags such as `:0.5.0`.

1. Push to a branch that contains the updated workflow. After CI passes, `main`
  publishes `:preview-dev`, the highest numeric `release/MAJOR.MINOR.PATCH`
  branch publishes `:preview-release`, and `feature/*`, `fix/*`, and `refactor/*`
  publish `:preview-branch`. CI checks the release refs on GitHub at promotion
  time. Older releases, non-versioned release branches, and other branches do
  not promote. A new highest release branch updates the preview only after its
  build passes. No release ref variable is needed.
2. The last successful promotion to the shared branch tag wins, and the slot
  keeps its data across branch changes.
3. If the package is public, the server can pull anonymously. If it is private,
  log in to `ghcr.io` as the server user with a package read-only credential.
  On an existing server, remove any old `PREVIEW_*_IMAGE` overrides that point
  to the separate preview package, then rerun `bash Docker/setup.sh` to install
  the updated Compose defaults. Wait for the relevant tags to be published
  before expecting all three health checks to pass.

### Configure the Server

Use the Linux account that will own the timer. It needs Docker daemon access,
Compose v2 with `up --wait`, `jq`, `openssl`, and a systemd user manager. If it must keep running
after logout, have the server administrator enable lingering with
`loginctl enable-linger <server-user>`. Docker daemon access is privileged;
restrict access to that account and its local files.

1. In `~/.config/homemaint`, add `domains.env` using the
  [domains template](../Docker/domains.env.example). Use three distinct preview
  hostnames with no scheme, port, or path. Add the prefixed settings from the
  [Entra template](../Docker/entra.env.example) to your existing `entra.env`;
  don't replace it. Keep both files local and readable only by the server user.
  Compose passes only explicitly mapped settings to the containers.
2. Give each slot dedicated single-tenant non-production API and SPA app
  registrations and a test Admin identity. Expose `access_as_user`, grant it
  to the matching SPA, and register exactly `https://<preview-domain>` as a
  SPA redirect. Follow [Entra authorization](api.md#entra-authorization).
  No client secret is needed. Use test users and empty preview databases, not
  production identities, secrets, or database copies. The three Compose volumes
  are independent. Use test SMTP credentials and recipients for reminder testing.
3. Point DNS for all three hostnames to Caddy. Use the
  [Caddy template](../Docker/Caddyfile.example) with the same hostnames from
  `domains.env`; validate and reload your Caddy configuration. This template
  assumes Caddy runs on the Docker host's network, where it can reach
  `127.0.0.1:18081` to `127.0.0.1:18083`. Caddy terminates HTTPS; the apps
  listen on container port `8080`, published only on loopback. Keep the template's
  HSTS directive on each HTTPS site. Do not expose
  the three upstream ports to the LAN. For containerized Caddy, see
  [Shared Caddy Network](#shared-caddy-network).
4. With the aliases seeded and the env files in place, run setup from the
  checkout on the server. It installs a server-owned copy in
  `~/.config/homemaint/docker-preview`, enables the user timer, and immediately
  runs reconciliation. It lists the preview containers after they pass their
  health checks. If reconciliation fails, setup prints the service journal and
  exits with an error; the timer remains enabled and will retry. Rerun setup
  when updating templates or scripts.

  ```bash
  bash Docker/setup.sh
  ```

Setup enables the reminder feature in each preview and generates a separate
SMTP encryption key for each slot on first run. Rerunning setup preserves the
keys in `~/.config/homemaint/docker-preview`. Keep each key file private and
retain it with the corresponding database to recover saved SMTP credentials.
On an existing preview server, update the checkout and rerun `bash Docker/setup.sh`
as the timer owner to apply the change. The timer alone does not update the
installed Compose file.

Sign in as the matching Admin, open **Settings > SMTP settings**, and configure
a test SMTP account. Add a reminder on an active activity. For automatic
delivery, open **Settings > Jobs > Scheduler settings**, select **Edit**, turn
on **In-container scheduler**, and select **Save**. It defaults to off. For a
one-off run, use **Trigger now** instead.

### Shared Caddy Network

When Caddy is a container, set `PREVIEW_PROXY_NETWORK` in
`~/.config/homemaint/domains.env` to the actual name of an existing user-defined
Docker network that Caddy already joins:

```dotenv
PREVIEW_PROXY_NETWORK=proxy
```

Rerun `bash Docker/setup.sh` to install the updated reconciler. It joins each
successfully reconciled preview to the shared network and repeats this when a
preview container is replaced. In the corresponding Caddy site blocks, use
`homemaint-preview-dev-1:8080`, `homemaint-preview-release-1:8080`, and
`homemaint-preview-branch-1:8080` instead of the loopback upstreams. Keep your
existing TLS and access restrictions. Other containers on the shared network
can also reach the previews directly, so use a trusted network.

Preview teardown does not remove the shared network. If you change or unset
`PREVIEW_PROXY_NETWORK`, disconnect the old network from existing previews
manually if you need to remove that access before the containers are replaced.

### Integration Keys Behind Caddy

Caddy terminates public HTTPS and forwards requests over HTTP to the Docker
preview ports bound to `127.0.0.1`. Integration keys work through this route
without an HTTPS listener on the API. Keep the published ports bound to loopback
and do not expose the HTTP upstream directly to external clients: the API does
not enforce HTTPS itself.

Upgrading from 0.6.1 drops saved proxy settings without changing integration
keys. If you configured an `@integrationReads` route, remove its dedicated
`reverse_proxy` rule so integration reads use the regular upstream. Reload
Caddy before retiring the extra listener. Remove `IntegrationKeys__TrustedProxyIp`
after switching to the regular upstream.

### Optional Host Data Directories

Each preview defaults to its own Docker-managed volume. To store its database
in a host directory instead, add the corresponding setting to
`~/.config/homemaint/domains.env`:

```dotenv
PREVIEW_DEV_DATA_DIR=/srv/homemaint-data-dev
PREVIEW_RELEASE_DATA_DIR=/srv/homemaint-data-release
PREVIEW_BRANCH_DATA_DIR=/srv/homemaint-data-branch
```

Setup creates missing directories with mode `0700` and owner `1654:1654`, the
standard image's `app` user and group. Run `sudo -v` first if setup needs to
create directories under `/srv`, then run setup as your normal server user.
Alternatively, have an administrator create the directories ahead of time.
Setup leaves existing permissions and ownership unchanged, so make sure the
app can write to existing directories. Use distinct absolute paths, never the
production data directory. Unset or empty settings keep the corresponding
Docker volume. The app still opens `/data/home-maintenance.db` inside each container.

When updating an existing install, run `bash Docker/setup.sh` to install the
updated Compose file. Changing a mount does not copy an existing database:
back up and restore it to the new directory before reconciling, or start with
an empty preview database. Teardown does not delete host data directories.

### Verify and Roll Back

- Check `https://<preview-domain>/api/health` for each hostname. In a browser,
  sign in as the matching test Admin, then confirm an unauthenticated request and
  a non-approved test user cannot read maintenance records. A successful health
  check only verifies readiness, not Entra configuration or authorization.
- After a failed CI build or a push to an unrelated branch, confirm the applicable
  preview alias digest did not change. After a trusted promotion, verify only
  the target slot changes container ID on the next poll. Record IDs before and
  after with `docker ps --filter label=com.docker.compose.project=homemaint-preview`.
  For a disposable preview, temporarily set its image override to a nonexistent
  tag and verify the journal reports a pull failure while the running container
  and other slots stay up. Remove the override after the check.
- For an image rollback, pin only the affected slot in `domains.env` with
  `PREVIEW_DEV_IMAGE`, `PREVIEW_RELEASE_IMAGE`, or `PREVIEW_BRANCH_IMAGE` set
  to the previous known-good `ghcr.io/seekdavidlee/eklee-home-maintenance@sha256:<digest>`.
  Record a known-good digest and back up that slot's SQLite data before upgrades.
  A binary rollback does not revert schema changes; restore a matching backup if
  necessary. Start `homemaint-preview.service` to apply the pin and check health.
  Remove the override and reconcile again to resume following the alias.

### Tear Down Previews

Run the [teardown script](../Docker/teardown.sh) from the checkout as the same
server user who ran setup:

```bash
bash Docker/teardown.sh
```

It disables the timer, stops any running reconciliation, and removes only the
preview containers and their Compose network. It keeps the SQLite volumes, local
configuration, and installed systemd files. Caddy and production are untouched.
Run `bash Docker/setup.sh` to enable the previews again.

## Runner-Local Browser Tests

Playwright runs Chromium against a loopback-only Docker container, not Azure
Container Apps. The scenario creates equipment, creates an activity linked to
it, logs a completion, and verifies all three after page reloads. CI removes the
container and its named SQLite volume even when a test fails. No shared database
or delete endpoint is used. This does not test interactive MSAL sign-in or Azure ingress.

Full maintainer setup configures E2E automatically. With an existing maintainer
profile, configure just E2E without redeploying Container Apps:

```powershell
./Deployment/Setup-Maintainer.ps1 -GitHubRepository <owner>/<repository> -E2eOnly
```

Sign in to `az` as a user in the maintainer tenant who can create app registrations
and grant application permissions. Sign in to `gh` with repository admin access.
Setup creates or reuses the E2E API and CI client, grants the `E2E.Tester` app role,
and configures GitHub OIDC and the four `E2E_*` environment variables. It restricts
`runner-e2e` to `main`, `release/*`, `feature/*`, `fix/*`, `doc/*`, and
`refactor/*`. Use GitHub branch rules to limit writes to trusted contributors:
workflow code on these branches can use the dedicated `E2E.Tester` identity,
which has no Azure resource permissions. Setup adds missing patterns, including
when upgrading the previous `main` and `release/*` policy. It stops on unexpected
branch or tag rules rather than replacing them. Use `-WhatIf` to preview changes.

The suite runs automatically on pushes to allowed branches and must pass before
the workflow publishes the runtime image. Pull requests do not trigger
the suite. Pushes outside the allowed patterns cannot use the `runner-e2e`
environment and cannot publish through this workflow.

The E2E image is built as `runner-e2e` and is never published. The Playwright
runner attaches the access token only to requests to the loopback API, while
the API validates the token and checks the tenant, client, principal, and role.
The published `runtime` target retains delegated-user authentication.

## Monitoring And Failure Logs

Full setup provisions `${prefix}-logs`, a Log Analytics workspace with 30-day
retention, and `${prefix}-insights`, a workspace-based Application Insights
resource. Application Insights tables explicitly use 30 days for both analytics
and total retention. The Container Apps environment forwards console and system
logs to the same workspace, including Kestrel logs and container startup failures.

The API enables Application Insights when `APPLICATIONINSIGHTS_CONNECTION_STRING`
is configured by Bicep. It collects request and dependency telemetry and API logs.
New telemetry uses the service name `eklee-home-maintenance` in Application Map.
Set the API container's `OTEL_SERVICE_NAME` environment variable to a nonblank
value before starting the API to override it. Existing telemetry retains its
original service name.

Successful `GET /api/health` probes do not export request telemetry, routine
per-request logs, or routine child spans to Application Insights. Error and
exception logs are retained independently of trace sampling, including for
unrelated requests. Routine health logs below Error and non-error child spans are
suppressed even when a probe fails. Failed health requests and error child spans
remain subject to trace sampling and may not be exported. This filtering requires
no additional deployment settings and does not disable the readiness probe or
change its anonymous `200` and `503` responses.
The API also omits its own completion log for successful health probes. Container
Apps console and platform logs are separate from this export filter. For Docker
previews, check container logs for Kestrel and startup failures and check Caddy
logs separately for public TLS or reverse proxy failures.

Persistence failures log the original exception, stack trace, and SQLite error
codes before returning a generic `503`. Unexpected API failures also log the
original exception. Responses never include those internal details. Do not add
request bodies, bearer tokens, connection strings, or maintenance notes to logs;
restrict access to monitoring resources because exception details can contain
internal file paths and operational information.

Publish an image containing the updated API before rerunning `Setup.ps1`, select
**Full setup**, and choose that new image digest. Setup deploys a published image;
it does not build the local API. A version-only update does not provision the
workspace, Application Insights, or telemetry environment variables. Telemetry
ingestion is only verifiable after deployment and can take several minutes.

After deploying the updated image, check requests from the new revision's time
window in Application Insights. Successful health requests should be absent;
failed health requests and unrelated API requests are subject to trace sampling.
Do not break a production database to generate a failed probe.

In the Log Analytics workspace's Logs view, inspect persistence exceptions:

```kusto
AppExceptions
| where TimeGenerated > ago(1h)
| order by TimeGenerated desc
| project TimeGenerated, ExceptionType, OuterMessage, InnermostMessage, OperationId
```

Inspect API traces, container output, and platform events:

```kusto
union isfuzzy=true AppTraces, ContainerAppConsoleLogs_CL, ContainerAppSystemLogs_CL
| where TimeGenerated > ago(1h)
| order by TimeGenerated desc
| take 100
```

Monitoring enables diagnosis; it does not repair SQLite write or locking failures
on the mounted Azure Files share. Use the resulting exception details to identify
the underlying persistence failure.

## SQLite Storage And Updates

The Container App mounts a dedicated Azure Files SMB share read/write at `/data`.
`ConnectionStrings__HomeMaintenance` points to `/data/home-maintenance.db`.
The image refuses to run without that mount or with an existing database in WAL
mode. New files use SQLite's default DELETE rollback journal. Storage account
keys are required for this Container Apps SMB mount; Bicep supplies the key
directly to environment storage and never outputs it. Rotate keys with a planned
remount. Shared-key access is enabled, HTTPS/SMB encryption is required, and blob
public access is disabled. The storage endpoint remains public and key-protected;
private networking is not included.

The volume uses `mountOptions: 'nobrl'` to disable SMB server-side byte-range lock
requests that can cause SQLite commits to fail with `SQLITE_BUSY` even for a new
database with no competing writer. Container Apps supports this per-volume mount
option; see Microsoft's [Azure Files mount options guidance](https://learn.microsoft.com/en-us/troubleshoot/azure/azure-kubernetes/storage/mountoptions-settings-azure-files).
Apply mount changes through `Setup.ps1` **Full setup** so old replicas drain before
the new revision starts. A version-only image update does not apply Bicep changes.
This is an infrastructure-only change; it does not require another image build.

> [!WARNING]
> SQLite over a network filesystem remains vulnerable to filesystem locking and
> I/O failures. `nobrl` removes cross-client byte-range lock protection: enforce
> at most one API process and replica, and never open the live database from
> another container, app, maintenance job, or SQLite CLI. One replica and rollback
> journaling do not prove Azure Files is safe for every workload. Azure can
> temporarily exceed the replica target during platform maintenance, so this
> configuration cannot guarantee a single database writer. Validate
> persistence, concurrent requests, restarts, and integrity in your Azure
> environment before relying on this for important data. If multiple database
> processes or clients are required, use a database architecture designed for them
> rather than relying on this mount option.

The minimum replica count is zero and the maximum is one. With the default HTTP
scale rule, the app can scale to zero after inactivity and starts again on an
HTTP request. Azure's default cooldown is 300 seconds; actual timing varies.
The first request after scale-to-zero can take longer while the app starts.
Scheduled reminder requests, when enabled, also wake the app. Storage and other
Azure resources can still incur charges while the app is scaled to zero.
Multiple-revision mode is
used only so the hook can explicitly deactivate all old revisions. Before every
provision, the hook deactivates old revisions and checks that their replica lists
are empty. If shutdown is still in progress, setup stops; rerun it after shutdown.
A unique suffix creates a new revision even for an unchanged image. The
postprovision hook checks exactly one active revision and the fixed scale limits.

Updates intentionally interrupt availability. Never run simultaneous setup or
deployment jobs, manually reactivate an old revision, or use rolling image updates:
replica limits apply per revision, not across revisions. Serialize manual updates
for this app and do not share the SQLite file with other apps.
If provisioning fails after shutdown, fix the failure and rerun setup; the app
may remain offline until the new revision becomes healthy.

For a consumer image-only update, run `Setup.ps1` and choose option 2. With one
existing azd environment it is selected automatically; otherwise choose from the
list. Sign Azure CLI into the target subscription beforehand. The script validates
the app and resource-group ownership, selects a release, resolves its digest,
stops old replicas, and changes only the container image with a new revision
suffix. It does not run `azd up`, provision resources, or mutate Entra registrations.
Rechecking replica limits and stopping old writers are necessary SQLite additions
to the reference's image-only process. If shutdown is still in progress, rerun
after it completes. The existing replica limits are preserved, so an image-only
update does not enable scale-to-zero on an older deployment.

Choose full setup when infrastructure or identity settings need reconciliation.
For maintainer setup, change the profile's digest and rerun the maintainer script.

### Infrastructure Compatibility

Full consumer and maintainer setup record the completed infrastructure revision
in the Azure resource group's `infraRevision` tag after provisioning and setup
checks succeed. Maintainer `-E2eOnly` neither provisions nor writes the tag.

Consumer version-only setup and maintainer CI compare that tag with the minimum
revision on the selected image digest before stopping any replicas. Consumer
setup displays the current image and, when the image carries version metadata,
its version; `-WhatIf` runs the same compatibility check without changing the
Azure deployment. Stable releases also publish `deployment-manifest.json` with
the release version, image digest reference, and minimum revision.

An untagged environment requires one full setup even if the application version
is unchanged. For the `0.4.0` backup rollout, use the checkout with the backup
infrastructure and revision `1`. Maintainers should complete full maintainer setup
before retrying a blocked Azure update. Don't add or raise the tag manually.
If the image lacks revision metadata, select a published image that includes it;
if Azure can't read the tag, check sign-in, subscription, and permissions.

When a new image requires infrastructure changes, increment
[the infrastructure revision](../Deployment/infra-revision.txt) in the same
change. Image-only releases that do not need new infrastructure keep the same
revision.

Share soft-delete retention protects deleted shares for seven days; it is not a
database backup. Do not run `azd down` unless you intend to remove the environment
and its persisted data. Never commit local azd environments, profiles, database
files, or backups.

## Database Backup And Recovery

Full setup provisions a private blob container in the same storage account and a
managed identity with access limited to that container. Version-only updates do
not provision these resources. Role-assignment permissions are required during
full setup, and blob access can take time to propagate. Each deployed database has
its own container. The API uses its identity, not browser credentials or storage
keys, to access backups.

In **Settings > Backups**, the app Admin can create a backup or restore a selected
copy. Restore validates the selected database and saves a verified copy of current
data before replacing it. The list identifies that copy as **Before restore**; use
it to undo a restore. The API serializes ordinary database operations within the
app while the backup or restore runs. Database requests can wait during this
operation; readiness checks use a separate connection.
Restore is rejected while a background job is running, and new jobs are rejected
while restore is in progress. This coordination applies only to the same process.
Backups are limited to 256 MiB, and the list shows up to the 100 most recent copies.
Restore requires the backup and running application to have the same major and
minor release version; patch versions can differ. Backups without valid version
metadata cannot be restored by this workflow.

The UI workflow requires a healthy live database whose migration history and
schema match the selected backup. For a corrupt or missing live database, use
[offline recovery](#offline-recovery). A missing database may be initialized as
empty on startup; do not treat that as recovered data. Neither workflow restores
an older schema after a migration.

The single-writer warning above still applies. The application cannot detect other
clients or prevent a concurrent deployment or platform-created replica from writing
the share. Stop those writers before restoring. This shared account is not an
independent disaster-recovery location: account deletion or compromise can affect
both the live database and its backups. Retain the matching reminder encryption key
separately. Choose backup frequency, retention, off-account copies and restore-drill
cadence for your recovery objectives; no automatic schedule or deletion is configured.

Before relying on recovery, perform a drill in a separate test environment: create
an activity and dated entry, create a backup, change the records, and restore the
backup through Settings. Confirm the original activity and entry reappear and
`/api/health` reports healthy SQLite. If recovery fails, do not resume normal use.
The **Before restore** copy can be restored through the UI while the live database
remains available and compatible, or through offline recovery otherwise.

### Local Docker Backups With SAS

The local Docker container does not need Azure CLI, a managed identity, or a
storage account key to use a private Azure Blob container for backups. The app
still requires the usual [Entra configuration](api.md#entra-authorization) for
browser sign-in and Admin access.

1. Use a persistent `/data` mount writable by the image's `app` user. Set
  `ConnectionStrings__HomeMaintenance=Data Source=/data/home-maintenance.db;Foreign Keys=True`.
  For a bind mount, use a dedicated host directory outside the checkout that
  only the container user and trusted operators can access.
2. Generate an HTTPS-only, expiring SAS for an existing private Blob container
  (`sr=c`). Prefer a user delegation SAS if your Azure permissions allow it.
  Grant **Read** (`r`) for verifying and restoring backups, **Write** (`w`)
  for uploading backups and setting verification metadata, and **List** (`l`)
  for discovery. Write covers creation of backup blobs; **Create** (`c`) by
  itself is insufficient. **Delete** (`d`) is optional and only needed to
  delete a backup from Settings. The app does not create containers.
3. As the app Admin, open **Settings > Backups > Add SAS** and paste the full
  container SAS URL as issued by Azure into the **SAS connection string** field.
  You can also use this two-field connection string on one line. Replace both
  placeholders and paste the token as issued by Azure; a leading `?` is optional.

  ```text
  BlobEndpoint=https://<account>.blob.core.windows.net/<container>;SharedAccessSignature=<container-SAS-token>
  ```

  `BlobEndpoint` must include the container name. An account-only URL, an
  account SAS, a blob-scoped SAS, and additional connection-string fields
  such as `AccountKey` are not accepted. Save checks Azure access before
  changing the saved setting. The write check stages a small uncommitted
  block at the reserved `.home-maintenance-sas-check` name; Azure cleans it
  up automatically without requiring Delete permission.

The app generates the encryption key the first time a SAS is saved. No
environment variable or manual key setup is needed for SAS. The encrypted
setting and its owner-only key file live beside the database on `/data`, but
neither is included in SQLite backups. Keep the same mount when replacing the
container. Anyone with full access to the mount can access both files, so
restrict access to the mount and any full-volume copies.

To rotate an expiring SAS, generate a fresh token for the same container and
use **Replace SAS**. A failed replacement leaves the previous setting in
place. Confirm that listing and creating backups work before revoking the old
token. **Remove SAS** returns the app to its default Azure credential path;
it does not delete blobs. If no default credential is available, backups stay
unavailable until another SAS is saved.

For a live verification drill, use a disposable Docker data mount and a test
container with a SAS that lacks Delete permission. Save the SAS, create a test
activity and backup, then recreate the Docker container using the same mount
without configuring an encryption key, managed identity, or Azure CLI. Sign
in, verify the backup is listed, change the activity, and restore the backup.
Confirm the original activity and a **Before restore** copy are both present.

### Offline Recovery

This procedure requires downtime, a trusted checkout of the same application
release, .NET 10, Azure CLI, `jq`, access to the private backup container, and a
writable mount of the target Azure Files share on a trusted host. The operator
needs blob read access and appropriate share access; the app's managed identity
does not grant these permissions to the operator. Restrict access to all downloaded
and preserved files: they contain the complete database.

1. Pause deployments and other automation, deactivate every Container App revision,
   and confirm every revision's replica list is empty using `az containerapp
   revision list` and `az containerapp replica list`. Stop any other process,
   container, job, or host that can access the share. Keep all writers stopped
   through recovery; the command cannot verify this across hosts. Do not rely on
   a zero minimum replica count, which still permits scale-up.
2. Select a verified backup from the correct container. In a protected shell, set
   `ACCOUNT`, `CONTAINER`, and `BACKUP_ID` to the storage account, container,
   and chosen blob name. This example requires Bash and `jq`:

   ```bash
   umask 077 &&
   RECOVERY_DIR=$(mktemp -d) &&
   az storage blob show --account-name "$ACCOUNT" --container-name "$CONTAINER" \
     --name "$BACKUP_ID" --auth-mode login --output json > "$RECOVERY_DIR/metadata.json" &&
   jq -e '.metadata.verified == "true" and (.metadata.applicationversion | type == "string") and (.properties.etag | type == "string")' "$RECOVERY_DIR/metadata.json" &&
   BACKUP_VERSION=$(jq -er '.metadata.applicationversion' "$RECOVERY_DIR/metadata.json") &&
   BACKUP_ETAG=$(jq -er '.properties.etag' "$RECOVERY_DIR/metadata.json") &&
   az storage blob download --account-name "$ACCOUNT" --container-name "$CONTAINER" \
     --name "$BACKUP_ID" --auth-mode login --if-match "$BACKUP_ETAG" \
     --file "$RECOVERY_DIR/backup.db" --overwrite false
   ```

   Stop if any command fails, metadata is missing, or the ETag changed; do not
   substitute a guessed version. Recheck the selected account and container.
3. With the target share mounted and all other writers still stopped, set
   `DATABASE_FILE` to the absolute path of its `home-maintenance.db` file. From
   the matching release checkout, run:

   ```bash
   dotnet run --project Eklee.HomeMaintenance -- offline-restore \
     "$RECOVERY_DIR/backup.db" "$BACKUP_VERSION" "$DATABASE_FILE" --writers-stopped
   ```

   The command checks the version, integrity, foreign keys, and schema against
   the shipped migrations. It refuses SQLite journal, WAL, or shared-memory
   sidecars; preserve and investigate those files instead of deleting them. It
   saves the existing database bytes alongside the live file before replacement
   and prints their path. The saved file may itself be corrupt. Ensure the app
   identity can read and write the restored file on the share before restarting.
4. If recovery fails, keep writers stopped and retain the original and downloaded
   files. If replacement succeeded but verification fails, preserve the restored
   file and copy the printed pre-restore file back only while writers remain
   stopped. If no previous database existed, retain the restored file for
   investigation and retry with another verified backup. Reactivate only one app
   revision when ready, check `/api/health`, and verify representative activity
   and entry records before resuming automation and normal use. Retain or securely
   dispose of the recovery files according to your retention policy.

The Azure Files mount and full offline procedure require an environment-specific
recovery drill; local tests do not prove Azure SMB behavior or writer shutdown.

## Verification

Run the offline Docker preview checks used in CI:

```bash
bash .github/scripts/test-docker-previews.sh
```

With Bash and jq installed, you can still run the legacy Azure checks manually:

```bash
bash .github/scripts/test-workflows.sh
```

These cover ordered writer shutdown, stuck replicas, malformed Azure responses,
CLI failures, wrong scale/mount/URL, mutable image rejection, and image tags.
Shell scripts are checked out with LF endings through
[.gitattributes](../.gitattributes).

After setup, open the printed HTTPS URL and sign in as the configured Admin. Verify
`/api/health`, create an activity and entry, restart the app, and confirm the
records remain. Exercise concurrent writes and run offline `PRAGMA integrity_check`
against a backup. Confirm an unapproved user can request access but receives 403
for maintenance data, and unauthenticated API calls receive 401. Approve and
revoke access using test accounts, checking that refresh and subsequent protected
requests reflect each decision. Do not log tokens or personal claims. Confirm
only one revision is active and replica count is one.

Local compilation and smoke tests do not verify Azure quota, region availability,
SMB mount permissions/locking, tenant consent, or live Microsoft sign-in.