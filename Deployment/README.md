---
title: Home Maintenance Deployment
description: Deploy the Home Maintenance Tracker to Azure Container Apps with Azure Blob Storage
author: Home Maintenance Tracker
ms.date: 2026-08-23
ms.topic: how-to
---

## Overview

The deployment provisions the application resources in one Azure resource group:

* Azure Container App with external HTTPS ingress and scale-to-zero
* Azure Container Apps environment backed by Log Analytics
* Azure Storage account and the `maintenance` blob container
* User-assigned managed identity with `Storage Blob Data Contributor`
* A public GHCR image supplied through the `containerImage` parameter

The storage account rejects shared-key access and public blob access. The API uses the
managed identity through `DefaultAzureCredential`.

## Prerequisites

* An Azure subscription and resource group
* Azure CLI with the Container Apps extension
* A public GitHub Container Registry image, or a repository that makes its package public
* Two Microsoft Entra app registrations:
  * An API registration exposing `api://<api-client-id>/access_as_user`
  * A SPA registration configured with the deployed HTTPS URL as a redirect URI and a
    delegated permission to the API scope
* The Entra object ID of the only permitted user

Create the resource group before deployment:

```powershell
az group create --name <resource-group> --location eastus
```

## Manual deployment

Copy the parameter example, replace every placeholder, and deploy it:

```powershell
Copy-Item .\Deployment\main.bicepparam.example .\Deployment\main.bicepparam
az deployment group create `
  --resource-group <resource-group> `
  --parameters .\Deployment\main.bicepparam
```

The deployment outputs the Container App URL. Add that URL as the SPA redirect URI in the
frontend app registration, then run the deployment again if the frontend build needs a
fixed redirect URI. The default frontend code uses the browser origin, so a fixed redirect
URI is not required for the standard single-domain deployment.

## GitHub Actions deployment

The workflow at `.github/workflows/build-and-deploy.yml` builds the multi-stage `Dockerfile`,
pushes immutable and `latest` tags to GHCR, and deploys the immutable commit tag.

Configure these GitHub Actions variables in the `production` environment:

| Variable | Purpose |
| --- | --- |
| `AZURE_RESOURCE_GROUP` | Target resource group |
| `AZURE_APP_NAME` | Optional Container App name; defaults to `home-maintenance` |
| `ENTRA_TENANT_ID` | Microsoft Entra tenant ID |
| `ENTRA_API_CLIENT_ID` | API app registration client ID |
| `ENTRA_FRONTEND_CLIENT_ID` | SPA app registration client ID |
| `ENTRA_ALLOWED_USER_OBJECT_ID` | Object ID of the permitted user |

Configure these GitHub Actions secrets:

| Secret | Purpose |
| --- | --- |
| `AZURE_DEPLOYMENT_CLIENT_ID` | Client ID of the Azure federated deployment identity |
| `AZURE_TENANT_ID` | Azure tenant ID |
| `AZURE_SUBSCRIPTION_ID` | Azure subscription ID |

The Azure deployment identity needs permission to deploy resources in the target resource
group. The GitHub repository's package must be public for Container Apps to pull the image
without a registry credential.

## Entra configuration

The API validates the tenant, API audience, and allowed user object ID at runtime. Bicep
passes these settings as Container App environment variables. The SPA's client ID,
authority, and API scope are embedded at image build time through the `VITE_*` build
arguments in the workflow.

The Container App's user-assigned identity is created by Bicep and assigned the Storage Blob
Data Contributor role on the storage account. No storage account key or connection string
is needed.
