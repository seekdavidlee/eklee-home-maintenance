<!-- markdownlint-disable MD013 -->
# Home Maintenance Tracker — Design Document

## 1. Overview

Home Maintenance Tracker is a single-tenant web application that helps one user (the
homeowner) track recurring home maintenance activities and record when each activity was
last performed. The initial activities are air filter replacement and water softener salt
replacement, but the system is designed so that **no activity is hard-coded**. Activities
are defined as data, so new activities can be added, edited, or removed without code
changes.

The solution follows the architecture and infrastructure-as-code patterns established in
[seekdavidlee/eklee-keyvault](https://github.com/seekdavidlee/eklee-keyvault): a React
(Vite) single-page application (SPA) frontend and an ASP.NET (.NET 10) backend API,
packaged into a single container image and deployed to Azure Container Apps. Azure Blob
Storage is the data store, Microsoft Entra ID handles user sign-in, and a user-assigned
managed identity provides passwordless access to Azure resources.

### 1.1 Goals

- Track an arbitrary set of recurring maintenance activities defined entirely as data.
- Record completion events (when an activity was performed) and compute the next due date.
- Serve a single user, authenticated through Microsoft Entra ID.
- Use Azure Blob Storage as the persistence layer (no relational database).
- Reuse the eklee-keyvault infrastructure and deployment patterns (Bicep IaC, managed
  identity, RBAC via scripts, GitHub Actions CI/CD, scale-to-zero Container Apps).

### 1.2 Non-Goals

- Multi-tenant or multi-user support (single tenant, single user only).
- Native mobile applications (the SPA is responsive and browser-based).
- Notifications/reminders via email or push in the first release (noted as future work).
- Relational reporting or analytics beyond simple due/overdue status.

### 1.3 Design Principle: Activities Are Data, Not Code

The central design constraint is that air filter replacement and water softener salt
replacement must not be special-cased anywhere in the codebase. They are two instances of
a single generic concept: a **Maintenance Task**. Any behavior that differs between
activities (how often it recurs, what unit the interval is measured in, custom fields) is
expressed through configurable properties on the task definition, not through
activity-specific branching logic.

## 2. Requirements

### 2.1 Functional Requirements

| ID   | Requirement                                                                                     |
|------|-------------------------------------------------------------------------------------------------|
| FR-1 | The user can create, read, update, and delete generic maintenance task definitions.             |
| FR-2 | Each task defines a recurrence interval (e.g., every 3 months, every 90 days).                  |
| FR-3 | The user can log a completion event for a task, optionally with a date and notes.               |
| FR-4 | The system computes the next-due date and due/overdue status from the last completion.          |
| FR-5 | The user can view all tasks with their status (up to date, due soon, overdue).                  |
| FR-6 | The user can view the completion history for a task.                                             |
| FR-7 | Tasks may carry optional custom fields (key/value) without schema changes.                       |
| FR-8 | Only the authorized user (validated via Entra ID) can access any data or endpoint.              |

### 2.2 Non-Functional Requirements

| ID    | Requirement                                                                              |
|-------|------------------------------------------------------------------------------------------|
| NFR-1 | Passwordless access to Azure resources via user-assigned managed identity.               |
| NFR-2 | All secrets/config injected via environment variables or Key Vault; none in source.      |
| NFR-3 | Infrastructure fully reproducible via Bicep templates.                                    |
| NFR-4 | Cost-efficient: Container App scales to zero when idle.                                    |
| NFR-5 | HTTPS-only; TLS 1.2 minimum; public blob access disabled; OAuth (RBAC) auth to storage.  |
| NFR-6 | The activity model is fully generic (no hard-coded activity types).                       |

## 3. Architecture

### 3.1 High-Level Architecture

```mermaid
flowchart TB
    User([Homeowner])
    subgraph Browser
        SPA[React SPA - Vite + MSAL]
    end
    subgraph ACA[Azure Container Apps]
        API[.NET 10 API - ASP.NET]
    end
    Entra[Microsoft Entra ID]
    subgraph Azure[Azure Resources]
        Blob[(Azure Blob Storage)]
        KV[Azure Key Vault]
        MI[User-Assigned Managed Identity]
    end

    User --> SPA
    SPA -- sign in / acquire token --> Entra
    SPA -- Bearer token / api calls --> API
    API -- validate JWT --> Entra
    API -- managed identity --> MI
    MI -- Storage Blob Data Contributor --> Blob
    MI -- Key Vault Secrets User --> KV
```

The SPA and the API are built into a single container image (the SPA is served as static
files by the API, and the API proxies `/api` routes). This mirrors the eklee-keyvault
single-container deployment model and keeps the Container App configuration simple.

### 3.2 Authentication and Authorization Flow

```mermaid
sequenceDiagram
    participant U as User
    participant S as SPA (MSAL)
    participant E as Entra ID
    participant A as .NET API

    U->>S: Open app
    S->>E: Authorization code + PKCE
    E-->>S: ID token + access token (audience api://<app-id>)
    S->>A: GET /api/tasks (Authorization: Bearer <token>)
    A->>A: Validate token (issuer, audience, signature)
    A->>A: Authorize single allowed user (oid/upn allowlist)
    A-->>S: 200 tasks JSON
```

- The SPA uses MSAL to sign in the user and acquire an access token scoped to the API's
  app registration (`api://<client-id>`).
- The API validates the JWT (Microsoft.Identity.Web / JwtBearer) against the tenant.
- Because this is single-user, the API additionally enforces an **allowlist** — the
  signed-in user's object id (`oid`) or UPN must match the configured allowed user.
  Everyone else receives `403 Forbidden`.

### 3.3 Access to Azure Resources

The API uses `DefaultAzureCredential` / user-assigned managed identity (via
`AZURE_CLIENT_ID`) to access Blob Storage and Key Vault — no connection strings or storage
keys. This matches the eklee-keyvault `AuthenticationMode=mi` pattern and its local
`AzureCliCredential` fallback for development.

## 4. Data Model

### 4.1 Generic Entities

Two entities capture everything, with no activity-specific types.

#### MaintenanceTask (definition)

```jsonc
{
  "id": "3f2a...-guid",
  "name": "Air Filter Replacement",
  "description": "Replace HVAC air filter",
  "category": "HVAC",              // free-form, optional
  "interval": {
    "every": 3,
    "unit": "Months"              // Days | Weeks | Months | Years
  },
  "lastCompletedUtc": "2026-06-01T00:00:00Z", // denormalized for quick status
  "isActive": true,
  "customFields": {                // arbitrary key/value, avoids schema changes
    "filterSize": "20x25x1",
    "brand": "Honeywell"
  },
  "createdUtc": "2026-01-10T12:00:00Z",
  "updatedUtc": "2026-06-01T00:05:00Z"
}
```

#### MaintenanceLogEntry (completion event)

```jsonc
{
  "id": "9b1c...-guid",
  "taskId": "3f2a...-guid",
  "completedUtc": "2026-06-01T00:00:00Z",
  "notes": "Used pleated filter",
  "customFields": {                // optional per-event data
    "cost": "12.99"
  },
  "createdUtc": "2026-06-01T00:05:00Z"
}
```

The two seed activities — air filter and water softener salt — are simply two
`MaintenanceTask` documents with different `interval` values. No code references either by
name.

### 4.2 Derived Status (computed, not stored)

The API computes status at read time from `lastCompletedUtc` and `interval`:

- `nextDueUtc = lastCompletedUtc + interval`
- `status`:
  - `UpToDate` — now < nextDueUtc − soonWindow
  - `DueSoon` — within the "soon" window before nextDueUtc (configurable, e.g. 7 days)
  - `Overdue` — now ≥ nextDueUtc
  - `Never` — no completion recorded yet

Keeping status derived (not persisted) means changing the cadence recalculates everything
without data migration.

## 5. Storage Design (Azure Blob Storage)

Blob Storage is used as a lightweight document store. One container, JSON blobs, organized
by a stable prefix scheme so listing and lookups are efficient.

### 5.1 Container and Blob Layout

Container: `maintenance`

| Blob path pattern                    | Content                                  |
|--------------------------------------|-------------------------------------------|
| `tasks/{taskId}.json`                | A single `MaintenanceTask` document       |
| `logs/{taskId}/{logId}.json`         | A single `MaintenanceLogEntry` document   |

- Listing all tasks = list blobs under `tasks/`.
- Listing a task's history = list blobs under `logs/{taskId}/`.
- Deleting a task deletes `tasks/{taskId}.json` and the `logs/{taskId}/` prefix.

### 5.2 Concurrency and Consistency

- Writes use blob **ETag / optimistic concurrency** (`If-Match`) to avoid lost updates.
- `lastCompletedUtc` on the task is updated in the same logical operation as writing a new
  log entry. Since Blob Storage has no cross-blob transactions, the write order is:
  1. Write the new `logs/{taskId}/{logId}.json`.
  2. Update `tasks/{taskId}.json` (`lastCompletedUtc`) with ETag check.
  If step 2 fails, it is retried; the log entry remains the source of truth and
  `lastCompletedUtc` can be reconciled by scanning the latest log entry.
- For a single user this is more than sufficient; there is effectively no write contention.

### 5.3 Why Not a Database

A single-user maintenance tracker has tiny data volume and simple access patterns. Blob
Storage removes the cost and operational overhead of a database while matching the
eklee-keyvault precedent of using Azure Storage for application data. If richer querying is
ever required, the same JSON documents can be indexed elsewhere without changing the write
path.

## 6. Backend API (.NET 10)

### 6.1 Project Structure

```text
HomeMaintenance.Api/
  Program.cs
  appsettings.json
  Auth/
    AllowedUserAuthorizationHandler.cs   // single-user allowlist
  Models/
    MaintenanceTask.cs
    MaintenanceLogEntry.cs
    MaintenanceInterval.cs               // Every + Unit enum
    MaintenanceStatus.cs                 // computed status enum
  Storage/
    IMaintenanceStore.cs                 // generic persistence abstraction
    BlobMaintenanceStore.cs              // Azure Blob implementation
  Services/
    IStatusCalculator.cs                 // derives next-due / status
    StatusCalculator.cs
  Endpoints/
    TaskEndpoints.cs                     // CRUD for tasks
    LogEndpoints.cs                      // create/list completion events
  setup-app-registration.ps1             // Entra app registration (as in reference)
```

The persistence abstraction `IMaintenanceStore` deals only in the generic `MaintenanceTask`
/ `MaintenanceLogEntry` types, reinforcing that no activity is special-cased.

### 6.2 API Surface

| Method | Route                              | Description                                  |
|--------|------------------------------------|----------------------------------------------|
| GET    | `/api/tasks`                       | List all tasks with computed status.         |
| POST   | `/api/tasks`                       | Create a task definition.                     |
| GET    | `/api/tasks/{id}`                  | Get a single task with status.                |
| PUT    | `/api/tasks/{id}`                  | Update a task definition.                     |
| DELETE | `/api/tasks/{id}`                  | Delete a task and its history.                |
| GET    | `/api/tasks/{id}/logs`             | List completion history for a task.           |
| POST   | `/api/tasks/{id}/logs`             | Record a completion event.                    |
| GET    | `/healthz`                         | Health check (unauthenticated).               |

All `/api/*` routes require a valid Entra token and pass the single-user allowlist check.

### 6.3 Configuration (environment variables)

The application uses one Microsoft Entra app registration for both the API and the React
SPA. That registration owns the `api://<client-id>/access_as_user` delegated scope and the
SPA redirect URIs, so the API and frontend share the same client ID.

Mirrors the eklee-keyvault variable style:

| Variable                | Purpose                                             |
|-------------------------|-----------------------------------------------------|
| `AZURE_CLIENT_ID`       | Managed identity client id (passwordless auth).     |
| `StorageUri`            | Blob endpoint, e.g. `https://<acct>.blob.core...`.  |
| `StorageContainerName`  | Blob container name (`maintenance`).                |
| `AuthenticationMode`    | `mi` in Azure, CLI credential locally.              |
| `AzureAd__TenantId`     | Entra tenant id.                                    |
| `AzureAd__ClientId`     | Shared API and SPA app registration client id.      |
| `AzureAd__Audience`     | `api://<client-id>`.                                |
| `AllowedUserObjectId`   | The single authorized user's Entra object id.       |

## 7. Frontend (React + Vite SPA)

### 7.1 Structure and Responsibilities

- React + Vite + TypeScript, MSAL for auth (`@azure/msal-react`).
- **Component framework: Fluent UI (`@fluentui/react-components`).** Chosen for its native
  fit with the Microsoft Entra ecosystem, accessible defaults, and ready-made components
  (data grid, forms, badges) that cover the Dashboard, task editor, and history views with
  minimal custom styling.
- Views:
  - **Dashboard** — all tasks with status badges (Up to date / Due soon / Overdue) and a
    one-click "Mark done" action.
  - **Task editor** — create/edit a generic task (name, description, interval, category,
    custom fields as dynamic key/value rows).
  - **History** — completion log for a selected task.
- The task editor renders `customFields` as a dynamic list, so new per-activity data needs
  no UI code changes — again keeping activities data-driven.

### 7.2 Auth and API Calls

- MSAL uses the shared app registration and acquires an access token for
  `api://<client-id>/access_as_user`, then attaches it as a Bearer token.
- The Vite dev server proxies `/api` to the local API (`http://localhost:5000`), matching
  the reference project's local workflow.
- Environment variables: `VITE_AZURE_AD_CLIENT_ID`, `VITE_AZURE_AD_AUTHORITY`,
  `VITE_AZURE_AD_REDIRECT_URI`.

## 8. Infrastructure as Code

Following the eklee-keyvault `Deployment/` conventions.

### 8.1 Deployment Folder

```text
azure.yaml                         // azd configuration for local infrastructure provisioning
Deployment/
  main.bicep                    // storage, container apps env, managed identity, RBAC, log analytics
  main.bicepparam               // maps local azd environment variables to Bicep parameters
  README.md
```

### 8.2 Provisioned Resources

| Resource                          | Purpose                                                  |
|-----------------------------------|----------------------------------------------------------|
| Azure Storage Account             | Blob container `maintenance` for tasks and logs.         |
| Azure Key Vault                   | Any secrets/config (RBAC authorization model).           |
| User-Assigned Managed Identity    | Passwordless access to Storage and Key Vault.            |
| Container Apps Environment         | Serverless host for the single-container app.            |
| Container App                     | Runs the SPA and API image after an image reference is supplied. |
| Log Analytics Workspace            | Logging and monitoring.                                  |
| (Optional) VNET + Private Endpoints | Private networking mode for Storage/Key Vault.          |

### 8.3 RBAC and Managed Identity

The first Bicep deployment creates a user-assigned managed identity and assigns it the
following role:

- **Storage Blob Data Contributor** — managed identity reads/writes maintenance blobs.

Creating the role assignment requires `Microsoft.Authorization/roleAssignments/write` at
the storage account scope. The subscription owner performs this operation locally through
`azd provision` using their Azure CLI sign-in. No storage account key or connection string
is used. When a GitHub image reference is supplied in a later provisioning run, Bicep creates
the Container App and attaches this identity to it.

### 8.4 Build and Deployment Responsibilities

The deployment process intentionally separates image publication from Azure infrastructure
provisioning:

- `.github/workflows/build-and-deploy.yml` builds the single SPA and API container image
  and pushes immutable commit-SHA and `latest` tags to GHCR. It has no Azure credentials or
  federated identity permission.
- The subscription owner can run `azd provision` without an image reference to create the
  shared infrastructure, managed identity, and Storage Blob Data Contributor assignment.
- After the GitHub image is available, the owner sets the GHCR commit-SHA image tag in the
  local `azd` environment and runs `azd provision` again. This creates or updates the
  Container App and attaches the existing managed identity.

This boundary is deliberate: the GitHub federated credential lacks permission to create the
managed identity role assignment, while the owner account has the authority required to make
that deployment safely.

## 9. Security Considerations

- Single-user allowlist enforced in the API in addition to Entra token validation.
- Passwordless (managed identity) access to all Azure resources; no keys or connection
  strings in source or config.
- Public blob access disabled; storage access only via OAuth/RBAC.
- HTTPS-only ingress; TLS 1.2 minimum; Key Vault soft-delete and RBAC authorization.
- Optional private networking (VNET + private endpoints) available for a hardened posture.
- Container image scanned via Dependabot (as in the reference repo).

## 10. Local Development

- API: `dotnet run` (listens on `http://localhost:5000`), using `AzureCliCredential` so the
  developer's `az login` session provides Storage/Key Vault access.
- SPA: `npm run dev` (Vite on `http://localhost:5173`) proxying `/api` to the API.
- Optional single-container Docker workflow (as in eklee-keyvault's `run-local.ps1`) that
  pre-fetches Azure CLI tokens and mounts them read-only.

## 11. Future Enhancements

- Reminders/notifications (email or push) when tasks become due or overdue.
- Recurring schedule refinements (e.g., seasonal cadences, day-of-month anchoring).
- Attachments (photos/receipts) stored as additional blobs per log entry.
- Export/import of task definitions as JSON.
- iCal feed of upcoming due dates.

## 12. Open Questions

1. Should "due soon" window be global or per-task configurable?
2. Should deleting a task soft-delete (archive) rather than hard-delete its history?
3. Is a custom domain desired for the Container App (as supported in the reference repo)?
