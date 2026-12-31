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

The HTTPS profile serves `https://localhost:7200` and loopback HTTP at `http://localhost:5200`. Use HTTPS for bearer tokens. If needed, trust the local development certificate with `dotnet dev-certs https --trust` on your machine. Normal local use requires no container, emulator, or Azure resource. Backup operations require a configured Azure blob container and access to it.

The anonymous readiness endpoint is `/api/health`. Development OpenAPI is available at `/openapi/v1.json`. Missing Entra configuration does not prevent readiness checks, but denies access to maintenance routes. Readiness verifies SQLite, not Entra discovery or permission to access private data.

Successful health probes are excluded from Application Insights request telemetry
and routine per-request logs and spans. Error and exception logs are retained;
failed requests and error spans remain subject to trace sampling. Readiness checks
and HTTP responses are unchanged; see
[monitoring and failure logs](deployment.md#monitoring-and-failure-logs).

## Entra Authorization

Register a single-tenant Entra API, expose a delegated scope, and configure these identifiers through ASP.NET Core configuration or environment variables:

| Environment Variable | Value |
|----------------------|-------|
| `Entra__TenantId` | Tenant GUID |
| `Entra__Audience` | Exact audience of the API access token |
| `Entra__AllowedUserObjectId` | Object GUID of the sole app Admin in the configured tenant |
| `Entra__RequiredScope` | Exact delegated scope name appearing in `scp` |
| `ConnectionStrings__HomeMaintenance` | SQLite connection string; default `Data Source=App_Data/home-maintenance.db;Foreign Keys=True` |
| `DEV_MODE` | Set to `true` to enable Admin database migration management; off by default |
| `Backups__ContainerUri` | HTTPS URL of the private Azure blob container used for backups |
| `Backups__ManagedIdentityClientId` | User-assigned managed identity client ID for blob access outside Development |

Configure the API registration to issue v2 access tokens. Send an API access token, not an ID token, with `Authorization: Bearer <access-token>`. The bearer middleware validates an RS256 signature against HTTPS Entra metadata, the tenant-specific v2 issuer, audience, and expiration with zero clock skew.

User authorization additionally requires an authenticated identity with exactly one `tid`, `oid`, and delegated `scp` claim, with the configured tenant and scope. The configured scope must be a complete space-delimited scope token. The configured Admin has access without an approval record. Other identities require an approved request for their exact tenant and object IDs. Tenant membership, application roles, display addresses, and application-only tokens do not grant access to user routes. Missing or invalid configuration denies access; there is no production bypass or local login endpoint.

Invalid or absent authentication returns 401; a valid token failing the relevant policy returns 403. No client secret is needed for API token validation. Keep tokens and secrets out of committed files and chat. The [HTTP request file](../Eklee.HomeMaintenance/Eklee.HomeMaintenance.http) reads its bearer token from the local environment.

Live Entra metadata discovery and a real delegated-token request have not yet been verified. In-process HTTP tests use test-only signing keys with real JWT validation; they do not change production authentication.

## Routes

Maintenance routes require Admin or approved-member access, except for the two
collection reads that also accept [integration keys](#integration-keys).
Access request routes require a valid delegated token; listing and decisions
additionally require the configured Admin. Identifiers are positive generated
integers. Maintenance creates return 201 with a Location header; updates
replace editable fields. Missing optional text is stored as null.

| Method | Path | Contract |
|--------|------|----------|
| GET | `/api/health` | Anonymous readiness; 200 healthy or 503 unavailable |
| GET | `/api/access/me` | Own `{ role, status, devMode }`; `devMode` is true only for the Admin when enabled |
| GET | `/api/database/migrations` | Dev-mode Admin only; `{ applied, rollbackVersion, pushVersion }` |
| POST | `/api/database/migrations/{version}/rollback` | Dev-mode Admin only; rolls back the latest applied migration and returns updated status |
| POST | `/api/database/migrations/{version}/push` | Dev-mode Admin only; applies the first pending migration and returns updated status |
| GET | `/api/database/backups` | Admin only; list up to 100 verified backups, newest first |
| POST | `/api/database/backups` | Admin only; create a verified snapshot, returning 204 |
| DELETE | `/api/database/backups/{id}` | Admin only; delete a verified backup, returning 204 or 404 if not found |
| POST | `/api/database/backups/{id}/restore` | Admin only; validate and restore a backup, returning 204 |
| GET | `/api/database/backups/sas` | Admin only; `{ configured, containerUrl, canDelete }` without credentials |
| PUT | `/api/database/backups/sas` | Admin only; validate and save `{ connectionString }`, returning the non-secret status |
| DELETE | `/api/database/backups/sas` | Admin only; remove the SAS setting, returning 204 without deleting blobs |
| POST | `/api/access/requests` | Submit own request; repeated pending submissions return the existing status |
| GET | `/api/access/requests` | Admin list; `status=Pending`, `Approved`, or `Declined`, plus `page` and `pageSize` |
| POST | `/api/access/requests/{id}/approve` | Admin approves a pending or declined request; 204 on success |
| POST | `/api/access/requests/{id}/decline` | Admin declines a pending request; 204 on success |
| POST | `/api/access/requests/{id}/revoke` | Admin revokes approved access; 204 on success |
| GET | `/api/integration-keys` | Admin only; paginated key metadata, newest issued first |
| POST | `/api/integration-keys` | Admin only; issue a key, returning 201 with its one-time value |
| GET, PUT | `/api/integration-keys/proxy` | Admin only; read or replace the trusted integration proxy IP list |
| POST | `/api/integration-keys/{id}/revoke` | Admin only; revoke and retain metadata, returning 204 or 404 if not found |
| POST | `/api/activities` | Create `{ name, description?, schedule?, equipmentId? }` |
| GET | `/api/activities` | List; `page`, `pageSize`, `includeArchived=false` |
| GET | `/api/activities/{id}` | Retrieve active or archived activity |
| PUT | `/api/activities/{id}` | Replace name, description, schedule, and equipment link; retain archive state |
| POST | `/api/activities/{id}/archive` | Idempotent archive preserving history |
| POST | `/api/equipment` | Create named equipment with optional details |
| GET | `/api/equipment` | List equipment by identifier; `page`, `pageSize` |
| GET | `/api/equipment/{id}` | Retrieve saved equipment details |
| PUT | `/api/equipment/{id}` | Replace the equipment name and optional details without changing activity links |
| POST | `/api/maintenance-entries` | Create `{ activityId, maintenanceDate, notes? }` |
| GET | `/api/maintenance-entries` | History; `page`, `pageSize`, `activityId`, `fromDate`, `toDate` |
| GET | `/api/maintenance-entries/{id}` | Retrieve an entry |
| PUT | `/api/maintenance-entries/{id}` | Replace activity, calendar date, and notes |
| DELETE | `/api/maintenance-entries/{id}` | Delete only the entry; 204 on success |

Activity names are trimmed, required, and limited to 200 characters; descriptions allow 2,000 characters. Entry notes allow 4,000 characters. Dates must be valid ISO calendar dates in `yyyy-MM-dd` form, without timezone conversion.

A recurring activity accepts a `schedule` such as `{ "interval": 3, "unit": "months", "firstDueDate": "2027-03-01" }`.
The interval is a whole number from 1 to 999; units are `days`, `weeks`, `months`, and `years`.
Omit the schedule or send `null` to leave the activity unscheduled or remove its schedule.

Set `equipmentId` to link an existing equipment record, or omit it or send `null` to leave the activity unlinked.
Activity responses include `equipmentId` and `equipmentName`. An unknown equipment ID returns 422.
Equipment requires a name and accepts `serialNumber`, `manufacturerName`, `warrantyDate`, `warrantyDetails`,
`purchaseDate`, and `notes`. Notes accept up to 300 characters. Removing a link does not delete the equipment record.

Activity responses include `schedule` and `nextDueDate`. Until a completion is logged, the next due date is the first due date.
After that, the API adds the interval to the latest actual completion date. For example, a March 15 completion on a three-month schedule is next due June 15, even if it was originally due March 1.
Month and year intervals use the last valid day when the target month is shorter. The due date is `null` when unscheduled or when the result exceeds the supported calendar range.
Edits, deletions, and reassignments affect the next due date on the next read. Use the `activityId` history filter to retrieve one activity's log.

New entries and reassignment require an existing active activity. An entry retaining its archived activity remains editable and deletable. There is no activity deletion or restoration endpoint.

Access request identity comes only from validated token claims. Optional name and email or preferred username are display metadata and may be absent. A declined request cannot be resubmitted, but the Admin can approve it later. A revoked user may submit a new pending request. Access is checked on every protected request, so revocation applies to existing tokens. All approved users share the same records.

Maintenance lists return `{ items, page, pageSize, totalCount }`. Defaults are page 1 and page size 20; the maximum page size is 100. Invalid bounds and offset overflow are rejected. Activities sort by identifier ascending; history sorts by maintenance date descending, then identifier descending. Date filters are inclusive; reversed ranges are rejected. Empty pages and activity filters with no matches are valid.

Backup listing returns an array of `{ id, createdAt, size, kind, restoreSeries, isVersionCompatible }`,
where `kind` is `manual` or `rollback`. `restoreSeries` is the backup's `major.minor`
release series (for example, `0.4`), or `null` when version metadata is missing or invalid.
`isVersionCompatible` indicates whether that series matches the running release;
it does not indicate whether the backup passes schema and integrity checks.
Backups are limited to 256 MiB. A configured SAS takes precedence over the
default credentials. With no SAS, Development uses Azure CLI credentials;
other environments use the configured managed identity.

The SAS API accepts the format in [Local Docker Backups With SAS](deployment.md#local-docker-backups-with-sas).
Saving verifies read, list, and write permissions before replacing any existing
setting. The encryption key is generated locally; no key configuration is
required. Invalid or rejected credentials return 422; unavailable storage or
unreadable saved settings return 503. If a saved SAS stops working, backup
operations fail rather than using a different container. The status exposes
only a query-free `containerUrl`, or `null` when unconfigured or unreadable.
`canDelete` is false when a configured SAS lacks Delete permission or is unreadable.

Each backup records the application release version in blob metadata. Restore
requires the same major and minor version; patch versions may differ. Backups
with missing or invalid version metadata are rejected. Restore also requires a
healthy live database with matching migration history and schema, validates
integrity and foreign keys, and stores a verified pre-restore copy before
replacing data. A running job or another restore returns 409. Database operations
are serialized within one process except for readiness checks, but external writers
and overlapping app replicas are not coordinated. Offline recovery for a corrupt
or missing live database is described in the
[recovery procedure](deployment.md#offline-recovery).

## Integration Keys

Manage integration keys with an Admin's delegated Entra token. To issue a key,
submit `name` (trimmed, 1 to 200 characters), `readActivities`, and
`readMaintenanceEntries` to `POST /api/integration-keys`. Select at least one
permission. The response is `{ metadata, key }` with `Cache-Control: no-store`.
Store the key in the caller's secret store. The API does not return it again.

The paginated list returns `{ items, page, pageSize, totalCount }`, with the
same bounds as maintenance lists. Each item contains `id`, `name`, `prefix`
(the first three characters), `createdAt`, the two read permissions, and
`revoked`. The API stores a verification digest, not the full key.

Send `Authorization: IntegrationKey <key>` over HTTPS on these routes only:

| Permission | Route |
|------------|-------|
| Activities | `GET /api/activities` |
| Maintenance Entries | `GET /api/maintenance-entries` |

The usual list filters and pagination still apply. The routes return 401 for a
missing, invalid, or revoked key in the absence of valid Entra authentication,
and 403 for a valid key without the selected permission. Keys cannot call
detail routes, write data, or invoke Admin operations. Keep credentials out
of URLs and do not enable authorization-header or response-body logging.

By default, the API requires HTTPS on the request it receives. The local HTTPS
profile supports integration requests. For Docker deployments, see
[Integration Keys Behind Caddy](deployment.md#integration-keys-behind-caddy)
to opt in to trusting the original HTTPS scheme from explicitly configured proxies.

`GET /api/integration-keys/proxy` returns `{ trustedProxyIp }`. To update it,
submit the same shape with `PUT`. Use up to 16 comma-separated non-loopback
unicast IP addresses or `null` to disable proxy trust. The saved list overrides the deployment
default immediately, including when saved as `null`.

Revocation takes effect on the next authentication. Online restore and offline
recovery mark every integration key in the restored database revoked, so an
older backup cannot reactivate a credential. Generate replacements after a
restore.

## Email Reminders And Jobs

The API defaults to disabled. `EmailReminders__Enabled=true` enables the feature.
For local testing, set `EmailReminders__EncryptionKey` through a secure local
configuration source to a base64-encoded random 32-byte key. Without a usable
key and stored SMTP credentials, SMTP status stays unconfigured. Azure setup
supplies the key from [Key Vault](deployment.md#email-reminders).

| Method | Path | Access And Contract |
|--------|------|---------------------|
| GET | `/api/reminders/status` | Approved users; `{ enabled, smtpConfigured }`, including when disabled |
| GET | `/api/reminders/smtp` | Admin; `{ server, username, sender, recipient, port }`, or 204 before settings exist |
| PUT | `/api/reminders/smtp` | Admin; same fields plus write-only `secret`, required on first save; omit to preserve it |
| GET | `/api/activities/{activityId}/reminders` | Approved users; array of saved reminder settings and latest delivery attempt |
| POST | `/api/activities/{activityId}/reminders` | Approved users; create `{ daysBefore, localHour, timeZone, recurring }`, returns 201 |
| GET | `/api/activities/{activityId}/reminders/{id}` | Approved users; retrieve one reminder |
| PUT | `/api/activities/{activityId}/reminders/{id}` | Approved users; replace reminder settings |
| DELETE | `/api/activities/{activityId}/reminders/{id}` | Approved users; remove the reminder, returns 204 |
| GET | `/api/jobs/executions` | Admin; paginated execution history, newest first |
| GET | `/api/jobs/scheduler` | Admin; `{ enabled, interval, unit }` for in-container scheduling; defaults to off and five minutes |
| PUT | `/api/jobs/scheduler` | Admin; save `{ enabled, interval, unit }` or send only `{ enabled }` to keep the current interval; returns the saved status |
| POST | `/api/jobs/trigger` | Admin; run enabled handlers immediately and return execution summaries |
| POST | `/api/jobs/scheduled` | Scheduler identity only; invoke enabled handlers when in-container scheduling is off |

Feature operations return 404 to authorized callers while disabled, except for
status. Direct reminder creation or updates return 409 when SMTP is unconfigured
or the activity is archived. Updating a reminder also returns 409 once any
delivery has been claimed, including failed attempts. Existing reminders are preserved. Invalid fields or
a sixth reminder return 422. SMTP `recipient` is a comma-separated string of one
to five valid email addresses; invalid or excess recipients return 422.
SMTP `port` is an integer from `1` to `65535`; invalid ports return 422.
Omitting it on save defaults to `587`. SMTP `server` is required and must be a
hostname or IP address, not a URL or host and port. Delivery requires STARTTLS.
Status remains unconfigured until the Admin saves SMTP settings.
The scheduler `interval` and `unit` must be supplied together when changing the
cadence. Acceptable intervals are whole numbers from `1` to `720` for `minutes`
and `1` to `12` for `hours`. Invalid ranges or units return 422; values that
cannot be read as an integer, such as `1.5`, return 400. Neither changes the
saved scheduler settings. The interval applies only to the in-container worker.

`daysBefore` is a nonnegative integer of calendar
days: `0` is the due date and `1` the previous day. `localHour` is an integer from
`0` to `23`. The supported IANA zones are `America/New_York`, `America/Chicago`,
and `America/Los_Angeles`.

`recurring` is an optional boolean on create and replace and defaults to `false`
when omitted. Responses include `recurring` and `delivery`, which is null until
an attempt is claimed.
Otherwise, it contains `dueDate`, `attemptHour` in UTC, and `state`: `Claimed`,
`Sent`, `Retry`, or `Failed`. It represents the latest attempt across due dates.
The edit restriction persists across future due dates. Deleting a reminder also
deletes its delivery records; a new reminder has no delivery history.

Delivery uses each active activity's computed `nextDueDate` and all configured
recipients in SMTP settings. A sent one-time reminder cannot send again. After
a successful completion advances `nextDueDate`, a sent recurring reminder is
eligible for the new date with the same offset, local hour, and time zone. An
unsuccessful completion or one that does not advance the due date does not re-arm
it. Completion neither sends email nor creates a new reminder or delivery record.
Unscheduled activities or missing credentials skip delivery. A nonexistent
local hour at spring-forward is skipped; a repeated
hour at fall-back uses its earlier occurrence. A job checks the current UTC hour
and never sends before the configured local hour. A first attempt is eligible for
less than 12 hours after that time. A transient SMTP rejection can be retried
at most twice, no more than once per UTC hour, and only less than 36 hours after
the configured send time. Scheduled retries depend on the deployment cadence;
manual triggers can also retry. Recipient-specific failures are not retried because
some recipients may already have received the message. The application does not
retry ambiguous delivery. See
[Delivery Troubleshooting](deployment.md#delivery-troubleshooting).

Job records include `id`, `name`, `trigger` (`Scheduled` or `Manual`), `startedAt`,
`finishedAt`, `status` (`Running`, `Succeeded`, `Failed`, or `Skipped`), and a
sanitized `outcome`. Missing SMTP does not fail dispatch or prevent other
handlers. Scheduler authorization requires the configured tenant, the exact
`EmailReminders__SchedulerObjectId`, `Jobs.Invoke`, and no delegated scope. It
does not authorize reads of history, activities, or settings. Both automatic
modes record `Scheduled`. Job triggers return 409 without writing a history
row when another execution or a database restore is in progress. The external
trigger also returns 409 when in-container scheduling is on. Turning the mode
off does not stop an admitted execution or change manual triggering.

## Error Contract

Errors return `{ error: { code, message, details } }`. Details are null unless safe field-validation information is available. Responses do not include SQL, local paths, configuration, tokens, or internal exception messages.

| HTTP Status | Code | Meaning |
|-------------|------|---------|
| 400 | `BAD_REQUEST` | Malformed body, identifier, query, date filter, or pagination |
| 401 | `UNAUTHORIZED` | Missing or invalid authentication |
| 403 | `FORBIDDEN` | Authenticated caller not permitted by the policy |
| 404 | `NOT_FOUND` | Missing record or route |
| 409 | `CONFLICT` | Archived activity, invalid state transition, or a job or restore in progress |
| 422 | `VALIDATION_ERROR` | Semantic validation failure or incompatible backup |
| 500 | `INTERNAL_ERROR` | Unexpected failure |
| 503 | `SERVICE_UNAVAILABLE` | Essential persistence unavailable |

## Persistence And Structure

[Program.cs](../Eklee.HomeMaintenance/Program.cs) composes the host. [Extensions.cs](../Eklee.HomeMaintenance/Extensions.cs) registers dependencies, JWT validation, authorization, middleware, and shared validation helpers. Controllers own HTTP contracts; models describe requests/responses; services own domain decisions and parameterized SQLite operations. The test project uses disposable real databases and in-process HTTP hosts.

Relative database paths resolve against the application's content root, not the shell directory. The parent directory and database are created at startup. Generated database files and sidecars are ignored by Git. SQLite is essential; startup fails if migrations cannot be applied, and no in-memory substitute is used.

[SchemaInitializer.cs](../Eklee.HomeMaintenance/Services/SchemaInitializer.cs) runs migrations once at startup from the [database directory](../Eklee.HomeMaintenance/database/). Each `YYYYMMDDHHMMSS` folder contains `push.sql` and `rollback.sql`. Applied versions are recorded in `SchemaMigrations`; pending scripts run in timestamp order in a single transaction. Unknown or missing migration history prevents startup. No seed records are created.

Create a new, later timestamped folder for each change. Keep existing scripts unchanged and include a rollback script that reverses the schema change and deletes its version from `SchemaMigrations`. Migration scripts are copied to build and publish outputs.

In dev mode, the Admin can roll back or push one migration at a time. `applied`
is ordered oldest first. `rollbackVersion` and `pushVersion` are null when the
corresponding action is unavailable. An ineligible timestamp returns 409; the
migration routes return 404 to the Admin when dev mode is off. Script execution
and migration state changes commit in the same SQLite transaction.

On every startup, pending migrations are applied automatically, including after
a rollback in dev mode. Dev-mode readiness checks migration history so recovery
remains available even when the first migration has been rolled back.
Back up before rolling back. Older schemas can make app features unavailable,
and reapplying migrations cannot recover deleted data.

Use a fresh SQLite database for this migration baseline. Databases created before equipment was folded into the initial migration are not upgraded in place. Stop the application and remove the old database before restarting, or point `ConnectionStrings__HomeMaintenance` at a new database path. Startup creates the schema automatically.

For databases already on the `20261203000000` baseline, the `20261204000000` migration adds an empty access-request table without changing existing records. Back up the database before upgrading. The configured Admin retains access without an entry; no other user is automatically approved. Rolling back the access migration deletes requests and approvals.

The reminder migration `20261206130611` replaces the three pre-release versions
`20261205000000`, `20261205233239`, and `20261205235735`. A database that applied
any of them must be rolled back with the older application before deploying this
version; otherwise startup rejects the unknown history. Back up the database,
then roll back the old reminder versions in reverse order, stopping at
`20261204000000` to preserve access requests. This deletes SMTP settings and
credentials, reminders, delivery records, and job history. Existing activities,
maintenance entries, equipment, and access requests remain. After deployment,
startup applies `20261206130611` automatically, whether or not dev mode is
enabled. Reconfigure SMTP and recreate reminders afterward.

Migration `20261212215015` enables recurrence for saved reminders without
changing their settings or delivery history. New reminders default to one-time.
It preserves a pending cycle when a completion logged
before the upgrade already advanced the due date past the last sent cycle.
The normal send window still applies. Rolling back removes the recurrence
setting and re-armed dates, but preserves reminder records and deliveries.

Migration `20261229204545` adds the in-container scheduler setting without
changing existing reminders or job history. Rolling it back removes the setting;
reapplying it defaults the scheduler to off.

Migration `20261230142321` adds an empty integration-key table without changing
maintenance records. Rolling it back removes the key records and invalidates
their credentials.

Migration `20261230153124` adds the in-container check interval. Existing
schedulers keep their enabled setting and start with a five-minute interval.
Rolling back discards the saved interval but preserves the enabled setting.

Local incremental build or publish output can retain the retired migration
directories. Remove those directories from generated `bin` and publish output,
or use a fresh artifacts directory, before running the new version locally.

Each operation opens and disposes a connection with foreign keys enabled and a two-second lock timeout. Write transactions keep activity-reference checks and changes atomic; list transactions keep counts and items consistent. The Microsoft.Data.Sqlite async API does not make SQLite's underlying I/O asynchronous; this local SQLite design does not assume database-server concurrency.

## Validation And Scope

```powershell
./.github/skills/unit-test-backend/scripts/Invoke-BackendUnitTests.ps1 -Filter 'FullyQualifiedName~Eklee.HomeMaintenance.Tests'
dotnet list Eklee.HomeMaintenance.slnx package --vulnerable --include-transitive
```

The backend tests cover validation, CRUD, recurring due dates, history preservation, archive/reassignment concurrency, filtering, pagination, fresh schema initialization, foreign keys, persistence failures, JWT validation, authorization denial, and HTTP envelopes.

The [React frontend](frontend.md) uses the same API and authorization policy. Recurring schedules track due dates, and optional email reminders are available when configured. No hardcoded activity categories or automatic user records are included.