---
title: Eklee Home Maintenance
description: Track home maintenance activities and history, run locally, and deploy to Azure Container Apps
---

## Introduction

Eklee Home Maintenance keeps a dated record of work around your home. Define your
own activities, record when you complete them, and find past work by activity or
date. A new database starts empty; there are no predefined activities.

The app uses a React and TypeScript frontend with an ASP.NET Core API and SQLite.
Microsoft Entra ID authenticates users. The configured user is the app Admin;
other users in the configured tenant can request access for Admin approval.
Azure deployments package the frontend and API in one container and keep the
database on a persistent file share.

## Activities and History

- Create and edit activities with a name and optional description.
- Log completed work with a calendar date and optional notes. Edit or delete
  individual entries from the history.
- Filter history by activity and inclusive date range.
- Archive activities you no longer track without losing their history. Existing
  entries remain editable, but new entries require an active activity.

See the [frontend guide](docs/frontend.md#workflows) for the UI workflows and the
[API reference](docs/api.md#routes) for endpoints and validation rules.

Consumer deployments can opt in to [email reminders and scheduled jobs](docs/deployment.md#email-reminders).
Legacy Azure maintainer setup and Docker preview setup enable the reminder feature by default.
Reminders use each activity's next due date. The Admin configures SMTP per app after deployment.
An always-running web Docker container can also use the opt-in
[in-container scheduler](docs/deployment.md#in-container-scheduler).

## Build Status

The [CI/CD workflow](.github/workflows/cicd.yml) builds and tests the .NET solution,
checks the frontend, and runs offline Docker deployment checks on branch pushes. Pull
requests do not trigger this workflow; verify the source commit's push results
before merging. CI publishes images for [Docker previews](docs/deployment.md#docker-previews);
it no longer deploys to Azure Container Apps.

## Cost

Local development needs no Azure compute or storage. Azure deployments can incur
charges for Container Apps, persistent Azure Files storage, Log Analytics, and
Application Insights. Estimate costs for your region and usage before provisioning.

## Which Setup Should I Use

| Audience           | Entry point                                                      | Purpose                                                       |
|--------------------|------------------------------------------------------------------|---------------------------------------------------------------|
| App consumers      | [Setup.ps1](Setup.ps1)                                           | Deploy or update a published image in your Azure environment. |
| Legacy Azure maintainers | [Setup-Maintainer.ps1](Deployment/Setup-Maintainer.ps1) | Manage an existing Azure setup manually. |
| Docker server operators | [Docker previews](docs/deployment.md#docker-previews)      | Run three non-production previews behind Caddy. |
| Local contributors | [Local development](#local-development)                          | Run the frontend and API without deploying.                   |

Both Azure deployment scripts run from the repository root and use
[azure.yaml](azure.yaml). Maintainer setup is not required for local development.

## Prerequisites

- Local development: .NET 10 SDK as selected by [global.json](global.json), and
  Node.js 24.2 or newer on the Node 24 line with npm.
- Azure deployment: Git, PowerShell 7.4 or newer, Azure CLI, Azure Developer CLI,
  an Azure subscription, and permission to provision resources and manage Entra
  app registrations. Deploying a published image does not require Node.js or .NET.
- Maintainer deployment: authenticated GitHub CLI access and permission to
  configure the GitHub `dev` environment and assign Azure resource-group roles.

## Local Development

### App Registration Setup

Register a single-tenant Entra API that issues v2 access tokens and exposes a
delegated scope. Register a separate SPA client, add `http://localhost:5173` as a
SPA redirect URI, and grant the SPA delegated permission to the API. Configure
the API with the tenant ID, token audience, allowed user's object ID, and required
scope name. Follow [API authorization](docs/api.md#entra-authorization) for the
exact settings. Neither registration needs a client secret for this flow.

### Running the ASP.NET Core API

From the repository root, with the Entra settings configured:

```powershell
dotnet dev-certs https --trust
dotnet run --project Eklee.HomeMaintenance --launch-profile https
```

The API listens at `https://localhost:7200`. SQLite uses a local file by default.
`/api/health` checks readiness without authentication; it does not verify Entra
sign-in or authorization. The development OpenAPI document is at `/openapi/v1.json`.

### Running the React Frontend

Use the [environment template](Eklee.HomeMaintenance.UI/.env.example) to configure
an ignored `.env` in the UI directory. Set the SPA client ID, tenant-specific
authority, registered redirect URI, and fully qualified API scope. These are
public settings; do not put tokens or secrets in the file. Keep the default
`/api` path to use Vite's HTTPS proxy. Follow the [frontend HTTPS guide](docs/frontend.md#https-and-preview)
to make Node trust the API certificate without disabling TLS verification.

In a second terminal at the repository root:

```powershell
npm --prefix Eklee.HomeMaintenance.UI ci --ignore-scripts --no-audit --no-fund
npm --prefix Eklee.HomeMaintenance.UI run dev
```

Open <http://localhost:5173> and sign in as the configured Admin. If Vite uses a
different port, update both the UI setting and the registered SPA redirect URI.
Other tenant users must obtain a delegated token and request approval before
accessing records. See [requester prerequisites](docs/frontend.md#public-configuration).

### Running Checks

Run the API tests and frontend checks from the repository root. On Windows
PowerShell, use `npm.cmd` in place of `npm` if the wrapper drops `--run`.

```powershell
dotnet test Eklee.HomeMaintenance.slnx
npm --prefix Eklee.HomeMaintenance.UI run lint
npm --prefix Eklee.HomeMaintenance.UI run build
npm --prefix Eklee.HomeMaintenance.UI test -- --run
```

## Consumer Deployment

Running the app in local Docker without a managed identity? See
[Local Docker Backups With SAS](docs/deployment.md#local-docker-backups-with-sas).

Run `./Setup.ps1` and select **Full setup** for a new environment. The script
collects the Azure target and allowed user's object ID, resolves a public GHCR
image to an immutable digest, and uses `azd up` to provision and deploy. Setup
configures Entra and registers the deployed HTTPS origin for SPA sign-in.

For an existing environment, choose the **version-only** option to change the
deployed image without reprovisioning. The [deployment guide](docs/deployment.md)
covers publishing the first image, dry runs, custom domains, and recovery.

> [!IMPORTANT]
> Keep one SQLite writer per environment. Deployments interrupt service while the
> old writer stops. Back up the database before upgrades; the persistent file
> share is not a backup.

## Maintainer Deployment

Use the [Docker preview setup](docs/deployment.md#docker-previews) for new
non-production environments. [Azure maintainer setup](docs/deployment.md#maintainer-profile)
is retained for existing installations and no longer receives updates from CI.

After setup, run this from the repository root on the Docker preview host as
the user who installed the previews. It requires Docker Compose, Docker
Buildx, `jq`, and access to the configured registry.

```bash
bash Docker/status.sh
```

The command reports container state and health for `dev`, `release`, and
`branch`, and compares each provisioned image with the registry digest for its
configured platform. It does not update containers. Exit code `0` means all
three slots are current and ready, `1` means at least one is missing, differs
from the registry, or is not ready, and `2` means a check could not complete.

## License

See [LICENSE](LICENSE).
