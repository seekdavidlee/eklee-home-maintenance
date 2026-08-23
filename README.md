---
title: Home Maintenance Tracker
description: Local development instructions for the Home Maintenance Tracker frontend and API
ms.date: 2026-08-23
ms.topic: how-to
---

## Run Locally

For authenticated local development, initialize the Azure and Entra resources before
starting either development server:

```powershell
az login
.\Deployment\Initialize-Deployment.ps1 -Prefix contoso
```

To configure the local API and frontend automatically after provisioning, include
`-ConfigureLocalDevelopment`:

```powershell
.\Deployment\Initialize-Deployment.ps1 -Prefix contoso -ConfigureLocalDevelopment
```

This writes the API values to .NET user secrets and creates `frontend/.env.local` with the
Entra and Vite proxy settings. The file contains local configuration and is ignored by Git.

The initializer creates or updates one shared API and SPA app registration and configures the
local redirect URI. Use the values it prints to complete the API user secrets and
frontend `.env.local` setup in [Configuration](#configuration). The frontend can run in
preview mode without this step, but sign-in and API access require it.

The application has two development servers:

* A React and Vite frontend at `http://localhost:5173`
* An ASP.NET API at `http://localhost:5219`

The Vite development server proxies `/api` requests to the API, so start the API before
using the frontend.

### Prerequisites

Install the following tools:

* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* [Node.js](https://nodejs.org/), including npm

### Start the API

In a terminal at the repository root, run:

```powershell
dotnet run --project .\HomeMaintenance.Api\HomeMaintenance.Api.csproj --launch-profile http
```

The API starts at `http://localhost:5219`. In development, Swagger is available at
`http://localhost:5219/swagger` and the health check is available at
`http://localhost:5219/healthz`.

### Start the Frontend

In a second terminal, run:

```powershell
Set-Location .\frontend
npm install
npm run dev
```

Open `http://localhost:5173` in your browser.

## Configuration

The API stores data in Azure Blob Storage and authenticates requests with Microsoft Entra
ID. Configure the backend with .NET user secrets for local development. They are stored
outside the repository and are not committed. On Windows, the values are stored under
`%APPDATA%\Microsoft\UserSecrets\HomeMaintenance.Api-local-development\`.

From the repository root, set the required values:

```powershell
dotnet user-secrets set "StorageUri" "https://<storage-account>.blob.core.windows.net" --project .\HomeMaintenance.Api
dotnet user-secrets set "AzureAd:TenantId" "<tenant-id>" --project .\HomeMaintenance.Api
dotnet user-secrets set "AzureAd:ClientId" "<api-application-client-id>" --project .\HomeMaintenance.Api
dotnet user-secrets set "AllowedUserObjectId" "<user-object-id>" --project .\HomeMaintenance.Api
```

Sign in to Azure locally before running the API. Your signed-in identity needs the
`Storage Blob Data Contributor` role on the configured storage account:

```powershell
az login
```

`StorageContainerName` defaults to `maintenance`; change it only when you need a
different container:

```powershell
dotnet user-secrets set "StorageContainerName" "maintenance" --project .\HomeMaintenance.Api
```

The table lists all supported backend settings. You can use user secrets locally,
environment variables in deployment, or `HomeMaintenance.Api/appsettings.json` for
non-secret defaults. Do not place secrets in an appsettings file that will be committed.

When `-ConfigureLocalDevelopment` is used, the script configures `StorageUri`,
`StorageContainerName`, `AzureAd:TenantId`, `AzureAd:ClientId`, and `AllowedUserObjectId` as
.NET user secrets. The Blob endpoint is read from the single storage account provisioned in
the resource group.

| Setting | Required | Purpose |
| --- | --- | --- |
| `StorageUri` | Yes | Azure Blob Storage account endpoint |
| `StorageContainerName` | No | Blob container name; defaults to `maintenance` |
| `AzureAd:TenantId` | Yes for authenticated API access | Microsoft Entra tenant ID |
| `AzureAd:ClientId` | Yes for authenticated API access | API app registration client ID |
| `AzureAd:Audience` | No | Token audience; defaults to `api://<AzureAd:ClientId>` |
| `AzureAd:Instance` | No | Entra authority base URL; defaults to `https://login.microsoftonline.com/` |
| `AllowedUserObjectId` | Yes for authenticated API access | Object ID of the permitted Entra user |
| `Maintenance:DueSoonWindowDays` | No | Number of days before a task is due to mark it due soon; defaults to `7` |

For environment variables, replace `:` with `__`. For example:

```powershell
$env:AzureAd__TenantId = "<tenant-id>"
$env:AllowedUserObjectId = "<user-object-id>"
```

The frontend runs in preview mode when `VITE_AZURE_AD_CLIENT_ID` is not set. To enable
sign-in and call the API, copy the existing template. This file is read by Vite and is
ignored by Git:

```powershell
Copy-Item .\frontend\.env.example .\frontend\.env.local
```

Set these values in `frontend/.env.local`:

| Setting | Required | Purpose |
| --- | --- | --- |
| `VITE_AZURE_AD_CLIENT_ID` | Yes for sign-in | Shared API and frontend app registration client ID |
| `VITE_AZURE_AD_AUTHORITY` | Yes for sign-in | Entra authority, such as `https://login.microsoftonline.com/<tenant-id>` |
| `VITE_AZURE_AD_API_SCOPE` | Yes for API calls | Delegated permission on the shared app registration, such as `api://<application-client-id>/access_as_user` |
| `VITE_AZURE_AD_REDIRECT_URI` | No | Redirect URI; defaults to the frontend's current URL |
| `VITE_API_PROXY_TARGET` | No | Vite API proxy target; defaults to `http://localhost:5219` |

To make the browser call an API other than the Vite proxy target, add this optional value
to `frontend/.env.local`:

```dotenv
VITE_API_BASE_URL=http://localhost:5219
```

`VITE_API_BASE_URL` may require CORS configuration on the API.

## Build

Build the frontend with:

```powershell
Set-Location .\frontend
npm run build
```

Build the API with:

```powershell
dotnet build .\HomeMaintenance.Api\HomeMaintenance.Api.csproj
```

## Deploy to Azure

GitHub Actions builds the SPA and API into one image and publishes it to GitHub Container
Registry. The subscription owner then provisions Azure Container Apps, Blob Storage, the
user-assigned managed identity, and Log Analytics locally through `azd`. Start with the
prefix-driven Azure and Entra initializer, then follow the image publication and `azd`
provisioning steps in the [deployment guide](Deployment/README.md).
