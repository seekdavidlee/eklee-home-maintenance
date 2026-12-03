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

Preview compatibility uses `host: true`, `allowedHosts: true`, and
`strictPort: false`, with no frame-busting HTML headers. This intentionally
broad development listener is for a trusted local/forwarded preview environment,
not an internet-facing production host. Do not expose its proxy publicly.

## Workflows

| Route | Behavior |
|-------|----------|
| `/` | Paginated activities with next due dates, overdue indicators, create/edit dialogs, and archive controls |
| `/activities/:id` | Next due date, activity log, completion logging, schedule editing, and archive controls |
| `/maintenance-entries` | History, all-activity lookup, inclusive date filters, pagination, edit links, confirmed deletion |
| `/maintenance-entries/new` | New-entry editor; activity is fixed when opened from its log, with today's date and blank notes by default |
| `/maintenance-entries/:id` | Retrieve and edit an existing entry; retain its archived activity if unchanged |

Select **Repeats** when creating or editing an activity to set its interval and first due date.
Open the activity and select **Log completion** to record the date the work was actually done.
The next due date moves from the most recent completion date, not the previous deadline.

Selectors load every activity page at 100 records per request, sequentially
with cancellation and a safety limit of 10,000 pages. An incomplete or excessive
lookup fails visibly rather than returning a truncated catalog. Catalog loads
and missing archived references are shared across consumers; missing lookups
use at most four concurrent requests. Activity writes invalidate the catalog.
No request is made per duplicate history-row reference.

Names are trimmed and limited to 200 characters, descriptions to 2,000, and
notes to 4,000. Dates use native calendar inputs and `yyyy-MM-dd` strings without
timezone conversion. From/To filters are inclusive and reject reversed ranges.
New maintenance and reassignment require active activities; archived activities
remain visible in history and can be retained by their existing entries.

Lists use server totals and ordering, page 1/page size 20 by default, and sizes
20/50/100. Filters and history pagination stay in the URL; editor return links
are restricted to local history/detail routes. Successful writes refresh affected
views. Deletion corrects an empty final page and its URL. Reads are canceled on
replacement/unmount and stale results cannot overwrite newer state.

Forms retain values and safe field errors on recoverable failures. Pending
writes disable duplicate submission and cancellation. Archive/delete dialogs
identify the affected record, trap focus, and restore focus when closed.
Errors cover malformed IDs, 400/422, missing records, archive conflicts, and
500/503 without rendering server internals. Empty databases stay empty; there
are no production mocks, preview switches, fixture defaults, or seeded records.

## Verification And Blockers

Colocated Vitest/React Testing Library tests isolate network and identity.
They cover configuration and URL safety, MSAL ordering/coordination, token
interception, separate access failures, portal gating, forms, routes, loading
and missing records, inclusive filters, all-page archived lookups, cancellation,
stale responses, CRUD refresh, confirmations, and final-page correction.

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