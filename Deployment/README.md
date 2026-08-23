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
* User-assigned managed identity with `Storage Blob Data Contributor`
* A public GHCR image supplied through the `containerImage` parameter

The storage account rejects shared-key access and public blob access. The API uses the
managed identity through `DefaultAzureCredential`.

## Prerequisites

* An Azure subscription and resource group
* Azure Developer CLI (`azd`)
* Azure CLI signed in with the subscription owner account
* A public GitHub Container Registry image, or a repository that makes its package public
* Two Microsoft Entra app registrations:
  * An API registration exposing `api://<api-client-id>/access_as_user`
  * A SPA registration configured with the deployed HTTPS URL as a redirect URI and a
    delegated permission to the API scope
* The Entra object ID of the only permitted user

The signed-in Azure identity must be able to create the Container App identity and assign
the `Storage Blob Data Contributor` role to it. Subscription Owner satisfies this
requirement. GitHub Actions does not deploy Azure infrastructure and must not be granted
permission to create role assignments.

## Local infrastructure deployment

The first `azd provision` run does not need an application image. It creates the shared
infrastructure and the owner-required managed identity role assignment. The Container App is
created when a later provisioning run receives a GitHub-published image.

### Provision shared infrastructure

```powershell
azd auth login
azd env new production --subscription <subscription-id> --location eastus
azd env set AZURE_RESOURCE_GROUP <resource-group>
azd env set APP_NAME home-maintenance
azd env set ENTRA_TENANT_ID <tenant-id>
azd env set ENTRA_API_CLIENT_ID <api-client-id>
azd env set ENTRA_FRONTEND_CLIENT_ID <frontend-client-id>
azd env set ENTRA_ALLOWED_USER_OBJECT_ID <allowed-user-object-id>
azd provision
```

Without `CONTAINER_IMAGE`, `azd provision` creates the Storage account, blob container,
Log Analytics workspace, Container Apps environment, user-assigned managed identity, and
Storage Blob Data Contributor role assignment. It deliberately does not create a Container
App. The local `azd` environment is stored under `.azure/` and is not committed.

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
frontend app registration, then run the deployment again if the frontend build needs a
fixed redirect URI. The default frontend code uses the browser origin, so a fixed redirect
URI is not required for the standard single-domain deployment.

## GitHub Actions image publication

The workflow at `.github/workflows/build-and-deploy.yml` builds the multi-stage `Dockerfile`
and pushes immutable commit-SHA and `latest` tags to GHCR. It does not sign in to Azure,
run Bicep, create a managed identity, or assign Azure RBAC roles.

Configure these GitHub Actions variables in the `production` environment:

| Variable | Purpose |
| --- | --- |
| `ENTRA_TENANT_ID` | Microsoft Entra tenant ID |
| `ENTRA_API_CLIENT_ID` | API app registration client ID |
| `ENTRA_FRONTEND_CLIENT_ID` | SPA app registration client ID |
| `ENTRA_ALLOWED_USER_OBJECT_ID` | Object ID of the permitted user |

The GitHub repository's package must be public for Container Apps to pull the image without
a registry credential.

## Entra configuration

The API validates the tenant, API audience, and allowed user object ID at runtime. Bicep
passes these settings as Container App environment variables. The SPA's client ID,
authority, and API scope are embedded at image build time through the `VITE_*` build
arguments in the workflow.

The Container App's user-assigned identity is created by Bicep and assigned the Storage Blob
Data Contributor role on the storage account. No storage account key or connection string
is needed.
