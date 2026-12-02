---
title: Eklee Home Maintenance API
description: Local configuration, route contracts, persistence, and validation for the home maintenance API
---

## Local Setup

Use the .NET 10 SDK selected by [global.json](../global.json). Package versions are managed in [Directory.Packages.props](../Directory.Packages.props).

```powershell
dotnet restore Eklee.HomeMaintenance.slnx
dotnet build Eklee.HomeMaintenance.slnx --configuration Release
dotnet run --project Eklee.HomeMaintenance --launch-profile https
```

The HTTPS profile serves `https://localhost:7200` and loopback HTTP at `http://localhost:5200`. Use HTTPS for bearer tokens. If needed, trust the local development certificate with `dotnet dev-certs https --trust` on your machine. No container, emulator, or Azure resource is required.

The anonymous readiness endpoint is `/api/health`. Development OpenAPI is available at `/openapi/v1.json`. Missing Entra configuration does not prevent readiness checks, but denies access to maintenance routes. Readiness verifies SQLite, not Entra discovery or permission to access private data.

## Entra Authorization

Register a single-tenant Entra API, expose a delegated scope, and configure these identifiers through ASP.NET Core configuration or environment variables:

| Environment Variable | Value |
|----------------------|-------|
| `Entra__TenantId` | Tenant GUID |
| `Entra__Audience` | Exact audience of the API access token |
| `Entra__AllowedUserObjectId` | Object GUID of the one permitted tenant user |
| `Entra__RequiredScope` | Exact delegated scope name appearing in `scp` |
| `ConnectionStrings__HomeMaintenance` | SQLite connection string; default `Data Source=App_Data/home-maintenance.db;Foreign Keys=True` |

Configure the API registration to issue v2 access tokens. Send an API access token, not an ID token, with `Authorization: Bearer <access-token>`. The bearer middleware validates an RS256 signature against HTTPS Entra metadata, the tenant-specific v2 issuer, audience, and expiration with zero clock skew.

The shared authorization policy additionally requires an authenticated identity with exactly one matching `tid`, `oid`, and delegated `scp` claim. The configured scope must be a complete space-delimited scope token. Tenant membership, application roles, and application-only tokens do not grant access. Missing or invalid configuration denies access; there is no development bypass or local login endpoint.

Invalid or absent authentication returns 401; a valid token failing the single-user policy returns 403. No client secret is needed for API token validation. Keep tokens and secrets out of committed files and chat. The [HTTP request file](../Eklee.HomeMaintenance/Eklee.HomeMaintenance.http) reads its bearer token from the local environment.

Live Entra metadata discovery and a real delegated-token request have not yet been verified. In-process HTTP tests use test-only signing keys with real JWT validation; they do not change production authentication.

## Routes

All maintenance routes require the shared policy. Identifiers are positive generated integers. Creates return 201 with a Location header; updates replace editable fields. Missing optional text is stored as null.

| Method | Path | Contract |
|--------|------|----------|
| GET | `/api/health` | Anonymous readiness; 200 healthy or 503 unavailable |
| POST | `/api/activities` | Create `{ name, description? }` |
| GET | `/api/activities` | List; `page`, `pageSize`, `includeArchived=false` |
| GET | `/api/activities/{id}` | Retrieve active or archived activity |
| PUT | `/api/activities/{id}` | Replace name/description, retain archive state |
| POST | `/api/activities/{id}/archive` | Idempotent archive preserving history |
| POST | `/api/maintenance-entries` | Create `{ activityId, maintenanceDate, notes? }` |
| GET | `/api/maintenance-entries` | History; `page`, `pageSize`, `activityId`, `fromDate`, `toDate` |
| GET | `/api/maintenance-entries/{id}` | Retrieve an entry |
| PUT | `/api/maintenance-entries/{id}` | Replace activity, calendar date, and notes |
| DELETE | `/api/maintenance-entries/{id}` | Delete only the entry; 204 on success |

Activity names are trimmed, required, and limited to 200 characters; descriptions allow 2,000 characters. Entry notes allow 4,000 characters. Dates must be valid ISO calendar dates in `yyyy-MM-dd` form, without timezone conversion.

New entries and reassignment require an existing active activity. An entry retaining its archived activity remains editable and deletable. There is no activity deletion or restoration endpoint.

Lists return `{ items, page, pageSize, totalCount }`. Defaults are page 1 and page size 20; the maximum page size is 100. Invalid bounds and offset overflow are rejected. Activities sort by identifier ascending; history sorts by maintenance date descending, then identifier descending. Date filters are inclusive; reversed ranges are rejected. Empty pages and activity filters with no matches are valid.

## Error Contract

Errors return `{ error: { code, message, details } }`. Details are null unless safe field-validation information is available. Responses do not include SQL, local paths, configuration, tokens, or internal exception messages.

| HTTP Status | Code | Meaning |
|-------------|------|---------|
| 400 | `BAD_REQUEST` | Malformed body, identifier, query, date filter, or pagination |
| 401 | `UNAUTHORIZED` | Missing or invalid authentication |
| 403 | `FORBIDDEN` | Authenticated caller not permitted by the policy |
| 404 | `NOT_FOUND` | Missing record or route |
| 409 | `CONFLICT` | Archived activity where an active activity is required |
| 422 | `VALIDATION_ERROR` | Semantic body validation failure |
| 500 | `INTERNAL_ERROR` | Unexpected failure |
| 503 | `SERVICE_UNAVAILABLE` | Essential persistence unavailable |

## Persistence And Structure

[Program.cs](../Eklee.HomeMaintenance/Program.cs) composes the host. [Extensions.cs](../Eklee.HomeMaintenance/Extensions.cs) registers dependencies, JWT validation, authorization, middleware, and shared validation helpers. Controllers own HTTP contracts; models describe requests/responses; services own domain decisions and parameterized SQLite operations. The test project uses disposable real databases and in-process HTTP hosts.

Relative database paths resolve against the application's content root, not the shell directory. The parent directory is created when persistence is first used. Generated database files and sidecars are ignored by Git. SQLite is essential; no in-memory substitute or fabricated success is used on failure.

[SchemaInitializer.cs](../Eklee.HomeMaintenance/Services/SchemaInitializer.cs) applies transactional upgrades using `PRAGMA user_version`. Version 1 creates activities and entries with restrictive foreign keys; version 2 adds activity/archive and filtered/unfiltered date-history indexes. Current version is 2. A newer unknown schema is rejected. No seed records are created. Back up existing data before future upgrades.

Each operation opens and disposes a connection with foreign keys enabled and a two-second lock timeout. Write transactions keep activity-reference checks and changes atomic; list transactions keep counts and items consistent. The Microsoft.Data.Sqlite async API does not make SQLite's underlying I/O asynchronous; this local single-user design does not assume database-server concurrency.

## Validation And Scope

```powershell
./.github/skills/unit-test-backend/scripts/Invoke-BackendUnitTests.ps1 -Filter 'FullyQualifiedName~Eklee.HomeMaintenance.Tests'
dotnet list Eklee.HomeMaintenance.slnx package --vulnerable --include-transitive
```

The focused gate passes 130 tests covering validation, CRUD, history preservation, archive/reassignment concurrency, filtering, pagination, schema upgrades, foreign keys, persistence failures, JWT validation, authorization denial, and HTTP envelopes. The Release build passes with no warnings or errors. No known vulnerable dependencies were reported at scaffolding time.

The approved additive [React frontend](frontend.md) uses the existing API without changing its contracts or authorization. Deployment, infrastructure, reminders, scheduling, uploads, and multi-user features remain deferred. No hardcoded activity categories or automatic user records are included.