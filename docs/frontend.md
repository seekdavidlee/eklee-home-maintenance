---
title: Home Maintenance Frontend
description: Live React frontend setup, delegated Entra access, workflows, and validation
---

## Local Setup

The additive application is [Eklee.HomeMaintenance.UI](../Eklee.HomeMaintenance.UI/package.json).
It uses React, strict TypeScript, Vite, MUI/icons, Emotion, React Router, MSAL
React/browser, and Axios. Source Sans 3 is bundled locally through Fontsource;
no external font request is required. The existing [API contract](api.md) remains
authoritative for permitted operations and due-date calculation.

Use Node 24.2 or a newer supported Node 24 release. From the repository root:

```powershell
npm --prefix Eklee.HomeMaintenance.UI ci --ignore-scripts --no-audit --no-fund
npm --prefix Eklee.HomeMaintenance.UI run build
npm --prefix Eklee.HomeMaintenance.UI run lint
npm --prefix Eklee.HomeMaintenance.UI test -- --run
npm --prefix Eklee.HomeMaintenance.UI audit
```

The lockfile pins registry packages and integrity hashes. The UI's
[npm configuration](../Eklee.HomeMaintenance.UI/.npmrc) selects the HTTPS npm
registry and enforces engines. Installation with npm 11.3.0 encountered a
dependency-tree bug; regeneration succeeded using npm 11.15.0. On Windows, use
canonical drive/path casing for the UI prefix. Vite and Vitest canonicalize
their roots to prevent duplicate module identities.

The scaffold workflow's preview tool owns the development server. No server
is started automatically, and no competing development task is provided.
Outside that workflow, the configured development command is:

```powershell
npm --prefix Eklee.HomeMaintenance.UI run dev
```

The default port is 5173. Vite may choose another available port; that origin
must match the configured and registered redirect URI. Hosting the built SPA
requires history fallback to the HTML entry point for its client-side routes.
No deployment implementation is included.

## Public Configuration

Use the [environment template](../Eklee.HomeMaintenance.UI/.env.example) to
configure ignored local environment values. Vite values are public build-time
configuration, not a place for client secrets, passwords, or tokens.

| Variable | Required Value |
|----------|----------------|
| `VITE_AZURE_AD_CLIENT_ID` | SPA registration client GUID, not the API client ID |
| `VITE_AZURE_AD_AUTHORITY` | HTTPS Microsoft login authority with the specific tenant GUID |
| `VITE_AZURE_AD_REDIRECT_URI` | Exact registered URI; HTTPS or loopback HTTP |
| `VITE_API_SCOPE` | One fully qualified exposed delegated API scope; not `.default` |
| `VITE_API_BASE_URL` | `/api` by default; HTTPS origin or exactly its `/api` path for separately approved direct-origin hosting |
| `VITE_API_PROXY_TARGET` | HTTPS backend origin; defaults to `https://localhost:7200` |

Register a single-tenant Entra SPA with the loopback redirect URI and delegated
permission for the existing API scope. Grant the required user/admin consent.
The API's tenant, audience, allowed user object ID, and delegated scope must
also be correctly configured as described in [API authorization](api.md#entra-authorization).
Tenant membership alone does not grant access. Requesters, including existing
guests, must be able to sign in and obtain a delegated API token issued by the
configured tenant. Grant consent as required by tenant policy. If assignment is
required on either Entra enterprise application, an administrator must assign
the requester there before sign-in or token acquisition can succeed. The app
does not invite users, perform directory lookups, or request Microsoft Graph permissions.

MSAL initialization and redirect handling finish before rendering the React
tree. The app then uses `MsalProvider` and `AuthenticatedTemplate` with the
resolved account. MSAL manages a session-storage cache; the app does not store
or log tokens itself. The shared Axios interceptor acquires an API access token
silently using the configured scope, coalescing concurrent token requests.
It never sends ID tokens or falls through to unauthenticated API transport.

Interaction-required failures show an explicit sign-in action. Sign-in and
sign-out redirects are coordinated; neither a token failure nor an HTTP failure
automatically starts a redirect or retries a write. Configuration errors,
sign-in failures, HTTP 401, and HTTP 403 have separate states. Private views
and portaled dialogs are hidden on access failure; mounted form values remain
retained. The API remains authoritative for `tid`, `oid`, and `scp` decisions.

## HTTPS And Preview

Start the existing API using its documented HTTPS profile. Trust its
development certificate for the browser and supply Node with the appropriate
public certificate/CA PEM through `NODE_EXTRA_CA_CERTS` before launching the
preview-owning VS Code process. Node trust is separate from browser/OS trust.
Keep private keys outside the UI and source control.

The [Vite proxy](../Eklee.HomeMaintenance.UI/vite.config.ts) forwards `/api`
unchanged to the HTTPS backend, with TLS verification enabled. Do not use
`secure: false` or `NODE_TLS_REJECT_UNAUTHORIZED=0`. The API client joins `/api`
exactly once and pins requests to the configured base origin. Same-origin
proxying needs no backend CORS changes. Direct-origin hosting remains a
separate topology requiring its own authorization and CORS review.

Preview compatibility uses `host: true` and `strictPort: false`, with no
frame-busting HTML headers. Vite's default host restrictions still apply.
For a forwarded preview that uses a trusted custom hostname, set
`__VITE_ADDITIONAL_SERVER_ALLOWED_HOSTS` to that hostname (without a scheme or
port) in the environment of the process that launches Vite. Do not expose the
development server or its proxy publicly.

## Workflows

| Route | Behavior |
|-------|----------|
| `/` | Upcoming maintenance dashboard with completion and history actions |
| `/activities` | Paginated activities with equipment names, next due dates, create/edit dialogs, and archive controls |
| `/activities/:id` | Next due date, completion logging, schedule and equipment editing, and archive controls |
| `/equipment` | Paginated inventory with links to view and edit equipment |
| `/equipment/new` | Add equipment |
| `/equipment/:id` | View and edit saved equipment |
| `/settings/users` | Admin-only review of pending, approved, and declined access requests (`/users` redirects here) |
| `/settings/jobs` | Admin-only execution history, manual runs, and in-container scheduler setting when email reminders are enabled |
| `/settings/smtp` | Admin-only SMTP configuration when email reminders are enabled |
| `/settings/database` | Admin-only applied migration history and controls when backend dev mode is enabled |
| `/settings/backups` | Admin-only backup operations and SAS destination settings |
| `/settings/integrations` | Admin-only integration key creation and revocation |

In **Settings > Integrations**, select **Generate key**, enter a name, and choose
**Activities**, **Maintenance Entries**, or both. Both boxes start unchecked.
Copy the full key before closing the confirmation dialog; only its prefix and
metadata are available later. Revoke a key from the list and confirm the action
to stop further access. See the [integration key API](api.md#integration-keys)
for the exact routes and HTTPS requirements.

An unapproved user can select **Request access** and then **Refresh status**.
Pending and declined users cannot access maintenance records. A declined user
cannot submit again; the Admin can approve the original request from **Declined**.
Once approved, refresh enters the app without another sign-in. The Admin can
revoke an approved user from **Settings** > **Users**; a revoked user can request access again.
The configured Admin is not listed as an approval and cannot be revoked there.

The Admin can open **Settings** even when reminders are disabled. It opens
**Users** by default, or **Jobs** when reminders are enabled. **Trigger now**
runs the same handlers as the scheduler and refreshes
history, including skipped and failed executions. **Scheduler settings** opens
a dialog showing the saved scheduler status and interval. Select **Edit** to
change **In-container scheduler**, **Check interval**, or **Interval unit**.
Select **Save** to apply the changes without restarting the app, or **Cancel**
to discard them. The scheduler defaults to off and does not control **Trigger now**.
The default is five minutes. Use whole numbers from 1 to 720 in **Minutes**
or 1 to 12 in **Hours**. You can save the interval while the scheduler is off.
See [switching scheduler modes](deployment.md#switch-scheduler-modes) before
turning it on where an external job is configured. Select **SMTP settings** to
configure SMTP or replace its secret. Add up to five recipient email addresses
individually, and remove addresses using the delete button. **SMTP server port** defaults to `587` and accepts whole
numbers from `1` to `65535`. Enter the hostname or IP address in **SMTP server**.
The secret field is blank after saving,
and leaving it blank on a later edit keeps the existing secret.

Under **Settings** > **Backups**, the Admin can create a backup, refresh the
list, or restore or delete a selected copy after confirming. Backups from a different
major or minor release remain listed, but show their restore series (for example,
**Restore on 0.4.x**) instead of a **Restore** button. If the version is unknown,
the row shows **Restore version unknown**. Both kinds of backup can still be deleted.
A successful restore also creates a **Before restore** copy of the previous data. A restore is rejected
while a background job is running. The app must be running with a healthy,
compatible database; see [recovery limitations](deployment.md#database-backup-and-recovery).
Use **Add SAS**, **Replace SAS**, or **Remove SAS** under **Backup destination**
to manage a custom container. The saved token is never shown. Delete backup is
not offered when the SAS lacks Delete permission. See the
[local Docker setup and rotation steps](deployment.md#local-docker-backups-with-sas).

In dev mode, **Settings** > **Database** lists applied migrations by timestamp.
Only the latest applied migration can be rolled back, and a warning dialog
requires confirmation. After rollback, the new latest row offers both
**Rollback** for itself and **Push** for the next pending timestamp. When no
migrations are applied, **Push** appears below the empty list. Back up before
rolling back; pending migrations are applied on restart, but reapplying them
does not restore deleted data.

Once SMTP is configured, open an active, scheduled activity to add, edit, or
remove up to five reminders. Choose the calendar days before the next due date, a whole local
hour, and US Eastern, Central, or Pacific time. **Recurring** is off for new
reminders and enabled for reminders saved before the option was introduced.
Once sent, a recurring reminder is scheduled again only when **Log completion**
or dashboard **Mark complete** advances the next due date. It keeps the same
offset, hour, and time zone, and does not send immediately on completion. A sent
one-time reminder stays sent. A reminder shows its latest delivery outcome and
due date once an attempt is claimed. It cannot be edited
after an attempt, including a failed attempt, even for later due dates. Duplicate
it to create a new reminder with the same settings, subject to the five-reminder
limit. In **Log only** mode, no reminders are sent. Saved reminders and their
delivery history stay visible, and the reminders are marked paused. You can
remove them, but cannot add, edit, or duplicate them until you restore a schedule.
Restoring a schedule makes saved reminders eligible under the same delivery rules.
Removing a reminder deletes its delivery records. Reminder controls are hidden if
SMTP is unconfigured; saved reminders are retained. See the
[deployment guide](deployment.md#email-reminders) for provider and delivery details.

The dashboard lists active activities by next due date, soonest first. Activities
with the same due date are ordered by identifier; unscheduled activities appear
last, also ordered by identifier. The first 10 are shown initially, and **Show
more** reveals five more at a time. When no active activities exist, the app
opens Activities and its create dialog after a successful load. A failed load
shows an error and retry action instead.

New activities default to repeating monthly, with the first due date set to
today. Select **Log only** when creating or editing an activity to record work
without an interval, due date, or overdue status. Clear **Log only** and supply
the schedule fields to restore a schedule. Changing modes keeps maintenance history.

To record completed work, select **Mark complete** on a dashboard tile, or use
**Log completion** on an active activity. Confirm or change the completion date,
optionally add notes, and select **Save entry**. For scheduled activities, the
next due date is based on the latest recorded completion, or the first due date
when there are no completions. A log-only activity stays unscheduled after
logging. Dashboard tiles show the latest completion date when available.
Select **View maintenance history** to open the activity's paginated history.

When creating or editing an activity, leave **Equipment** set to **No equipment**,
choose an existing item, or select **Add equipment**. Give the new item a name;
its serial number, manufacturer, purchase date, warranty date, warranty details,
and additional information are optional. Additional information is limited to 300 characters.
**Add equipment** opens a separate page. Saving returns to the activity with your
draft restored and the new equipment selected. Canceling restores the draft and
the previous selection. Both preserve your **Log only** selection. Save the
activity to apply the link.

Names are trimmed and limited to 200 characters, and descriptions to 2,000.
Dates use native calendar inputs and `yyyy-MM-dd` strings without timezone
conversion. The Activities and history lists use server totals and ordering,
page 1/page size 20 by default, and sizes 20/50/100. The dashboard loads the
activity catalog before sorting it and requests latest completion dates for
visible tiles. Successful writes refresh affected views. Reads are canceled on
replacement or unmount, and stale results cannot overwrite newer state.

Forms retain values and safe field errors on recoverable failures. Pending
writes disable duplicate submission and cancellation. Archive dialogs identify
the affected record, trap focus, and restore focus when closed. Errors cover
malformed IDs, 400/422, missing records, archive conflicts, and 500/503 without
rendering server internals. There are no production mocks or seeded records.

## Verification

Colocated Vitest/React Testing Library tests isolate network and identity.
They cover configuration and URL safety, MSAL ordering/coordination, token
interception, access requests and Admin decisions, separate access failures, portal gating, activity forms and routes,
empty and missing records, cancellation, stale responses, refresh, and confirmations.

The [frontend unit-test skill](../.github/skills/unit-test-frontend/SKILL.md)
provides setup and focused test scripts for this UI. Setup reports whether the
tooling is ready; only a passing runner result confirms test execution.

The initial audit's ten moderate development-tool findings traced to minimatch
advisory [GHSA-g3hv-75wg-m249](https://github.com/advisories/GHSA-g3hv-75wg-m249).
The manifest override pins patched minimatch 11.0.1. Re-audit reports zero
vulnerabilities; compatibility is checked through lint/build/tests. No remote
Dependabot alert closure or publication is claimed.

Real access remains unverified until public SPA/tenant/scope values, registered
redirects, delegated consent, API Admin configuration, HTTPS backend
availability, and Node certificate trust are supplied. Test identities do not
verify live Entra. Desktop/mobile browser checks of authenticated navigation,
forms, overflow, and refreshed writes remain for a configured test tenant. Live
delegated-token verification is an unverified follow-up, not a PR creation gate.