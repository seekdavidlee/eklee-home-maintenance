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
Tenant membership alone does not grant access. No registration or local login
endpoint is implemented.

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
| `/` | Paginated activities with equipment names, next due dates, create/edit dialogs, and archive controls |
| `/activities/:id` | Next due date, completion logging, schedule and equipment editing, and archive controls |
| `/equipment` | Paginated inventory with links to view and edit equipment |
| `/equipment/new` | Add equipment |
| `/equipment/:id` | View and edit saved equipment |

The create dialog opens automatically on the first successful load when no
active activities are found. Every activity created or edited in the UI has a
repeat interval and first due date.

To record completed work, open an active activity and select **Log completion**
next to **Next due**. Confirm or change the completion date, optionally add notes,
and select **Save entry**. The next due date updates based on the latest recorded
completion. Until the first completion, the first due date is used. Maintenance
history is available through the API, not the UI.

When creating or editing an activity, leave **Equipment** set to **No equipment**,
choose an existing item, or select **Add equipment**. Give the new item a name;
its serial number, manufacturer, purchase date, warranty date, warranty details,
and additional information are optional. Additional information is limited to 300 characters.
**Add equipment** opens a separate page. Saving returns to the activity with your
draft restored and the new equipment selected. Canceling restores the draft and
the previous selection. Save the activity to apply the link.

Names are trimmed and limited to 200 characters, and descriptions to 2,000.
Dates use native calendar inputs and `yyyy-MM-dd` strings without timezone
conversion. Lists use server totals and ordering, page 1/page size 20 by default,
and sizes 20/50/100. Successful writes refresh affected views. Reads are canceled
on replacement or unmount, and stale results cannot overwrite newer state.

Forms retain values and safe field errors on recoverable failures. Pending
writes disable duplicate submission and cancellation. Archive dialogs identify
the affected record, trap focus, and restore focus when closed. Errors cover
malformed IDs, 400/422, missing records, archive conflicts, and 500/503 without
rendering server internals. There are no production mocks or seeded records.

## Verification And Blockers

Colocated Vitest/React Testing Library tests isolate network and identity.
They cover configuration and URL safety, MSAL ordering/coordination, token
interception, separate access failures, portal gating, activity forms and routes,
empty and missing records, cancellation, stale responses, refresh, and confirmations.

The required repository setup and runner were invoked unchanged. Both still
target `Eklee.KeyVault.UI`: setup reports `Blocked` and the runner fails its path
check. Adapting those root scripts is outside this frontend's ownership. Direct
Vitest results are independent evidence, not a `Passed` result from that runner.

The initial audit's ten moderate development-tool findings traced to minimatch
advisory [GHSA-g3hv-75wg-m249](https://github.com/advisories/GHSA-g3hv-75wg-m249).
The manifest override pins patched minimatch 11.0.1. Re-audit reports zero
vulnerabilities; compatibility is checked through lint/build/tests. No remote
Dependabot alert closure or publication is claimed.

Real access remains unverified until public SPA/tenant/scope values, registered
redirects, delegated consent, API single-user configuration, HTTPS backend
availability, and Node certificate trust are supplied. Test identities do not
verify live Entra. Desktop/mobile browser checks of authenticated navigation,
forms, overflow, and refreshed writes remain for the preview-owning parent
workflow. Existing backend tests are unchanged and were not run by this
frontend-only task. No preview, handoff, branch, commit, or cloud action was
performed.