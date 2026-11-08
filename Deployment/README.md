---
title: Home Maintenance Deployment
description: Deploy the Home Maintenance Tracker to Azure Container Apps with Azure Blob Storage
author: Home Maintenance Tracker
ms.date: 2026-08-23
ms.topic: how-to
---

## Overview

The deployment provisions the application resources in one Azure resource group:

* Azure Container App with external HTTPS ingress and scale-to-zero when an image is supplied
* Azure Container Apps environment backed by Log Analytics
* Azure Storage account and the `maintenance` blob container
* User-assigned managed identity and signed-in user with `Storage Blob Data Contributor`
* A public GHCR image supplied through the `containerImage` parameter

The storage account rejects shared-key access and public blob access. The API uses the
managed identity through `DefaultAzureCredential`.

## Prerequisites

* An Azure subscription and resource group
* Azure Developer CLI (`azd`)
* Azure CLI signed in with the subscription owner account
* A public GitHub Container Registry image, or a repository that makes its package public

The signed-in Azure identity must be able to create the Container App identity and assign the
`Storage Blob Data Contributor` role to both the managed identity and signed-in user. Subscription
Owner satisfies this requirement. GitHub Actions does not deploy Azure infrastructure and must
not be granted permission to create role assignments.

The signed-in Entra user must also be allowed to create app registrations. In tenants that
restrict registration creation, use an Application Administrator or ask an administrator to
run the initializer.

## Initialize Azure and Entra

Run the initializer from the repository root after signing in to the intended tenant and
subscription. It creates the resource group, one shared API and SPA app registration,
its delegated scope, and local `azd` environment values. It also sets the
signed-in user's Entra object ID as the only permitted user.

The prefix must be 4 to 11 characters, start with a lowercase letter, and contain only
lowercase letters, digits, and hyphens. The 11-character limit leaves room for the unique
suffix in the Azure Storage account name.

```powershell
az login
	.\Deployment\Initialize-Deployment.ps1 -Prefix contoso
```

The command creates or updates these names:

| Resource | Name |
| --- | --- |
| Resource group | `<prefix>-home-maintenance-app` |
| Shared API and SPA registration | `<prefix>-home-maintenance` |
| Container App | `<prefix>` |
| Container Apps environment | `<prefix>-env` |
| Managed identity | `<prefix>-identity` |
| Log Analytics workspace | `<prefix>-logs` |
| Storage account | `<prefix-without-hyphens><unique-suffix>` |

The script is safe to rerun. Pass `-SubscriptionId <subscription-id>` to select a different
subscription or `-Location <azure-region>` to use a location other than `eastus`.

## Local infrastructure deployment

The initializer automatically selects the `azd` environment and runs `azd provision`. The first
provisioning run does not need an application image. It creates the shared infrastructure and the
owner-required managed identity role assignment. The Container App is created when a later
provisioning run receives a GitHub-published image.

```powershell
.\Deployment\Initialize-Deployment.ps1 -Prefix contoso
```

Without `CONTAINER_IMAGE`, `azd provision` creates the Storage account, blob container,
Log Analytics workspace, Container Apps environment, user-assigned managed identity, and
Storage Blob Data Contributor role assignments for both the managed identity and the signed-in
user. It deliberately does not create a Container App. The local `azd` environment is stored
under `.azure/` and is not committed.

### Create or update the Container App

After GitHub Actions publishes an image, set `CONTAINER_IMAGE` to its immutable commit-SHA
tag and run `azd provision` again:

```powershell
azd env set CONTAINER_IMAGE ghcr.io/<github-owner>/<repository>:<commit-sha>
azd provision
```

This run creates the Container App, attaches the managed identity, and deploys the specified
image. Subsequent image releases use the same two commands. If an image already exists, you
can set `CONTAINER_IMAGE` before the first `azd provision` and complete both stages in one
deployment.

The deployment outputs the Container App URL. Add that URL as the SPA redirect URI in the
shared app registration by rerunning the initializer. The default frontend code uses the
browser origin, so this URI must be registered before users sign in to the deployed app:

```powershell
.\Deployment\Initialize-Deployment.ps1 -Prefix contoso -FrontendRedirectUri https://<container-app-url>
```

## GitHub Actions image publication

The workflow at `.github/workflows/build-and-deploy.yml` builds the multi-stage `Dockerfile`
and pushes immutable commit-SHA and `latest` tags to GHCR. It does not sign in to Azure,
run Bicep, create a managed identity, or assign Azure RBAC roles.

Configure these GitHub Actions variables in the `production` environment:

| Variable | Purpose |
| --- | --- |
| `ENTRA_TENANT_ID` | Microsoft Entra tenant ID |
| `ENTRA_CLIENT_ID` | Shared API and SPA app registration client ID |
| `ENTRA_ALLOWED_USER_OBJECT_ID` | Object ID of the permitted user |

The initializer prints the values. Copy them into the GitHub environment before the first
image publication. This remains a separate step because the local Azure sign-in does not
grant access to your GitHub repository.

The GitHub repository's package must be public for Container Apps to pull the image without
a registry credential.

## Entra configuration

The API validates the tenant, API audience, and allowed user object ID at runtime. Bicep
passes these settings as Container App environment variables. The SPA's client ID,
authority, and API scope are embedded at image build time through the `VITE_*` build
arguments in the workflow.

The Container App's user-assigned identity and the signed-in initializer user are assigned the
Storage Blob Data Contributor role on the storage account. The former supports deployed API
access and the latter supports local development with `DefaultAzureCredential`. No storage
account key or connection string is needed.
