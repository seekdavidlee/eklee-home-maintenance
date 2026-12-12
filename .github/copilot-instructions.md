---
title: Eklee Home Maintenance Repository Guidance
description: Repository scope and confirmed development constraints for Eklee.HomeMaintenance
---

## Project Context

- This repository is `eklee-home-maintenance`; its API project is `Eklee.HomeMaintenance` and its approved React frontend is `Eklee.HomeMaintenance.UI`.
- Read the [README](../README.md) and relevant [API](../docs/api.md) or [frontend](../docs/frontend.md) guidance before implementation. Treat them as descriptions of current behavior; unapproved scope changes still need confirmation.
- The API, backend tests, and React frontend exist. Verify actual paths and contracts instead of assuming copied guidance describes implemented code.
- Track generic user-defined home maintenance activities and dated entries. Do not hardcode activity types or add automatic seed data.

## Confirmed Architecture

- Target .NET 10 (`net10.0`) with ASP.NET Core controller-based APIs.
- Organize the API with Controllers, Models, Services, Program.cs, and Extensions.cs. Reuse the source repository's organization, not its Key Vault functionality.
- Persist with SQLite using Microsoft.Data.Sqlite and parameterized SQL. Do not introduce an ORM, including EF Core or Dapper. Initialize and version the schema explicitly.
- Require Microsoft Entra delegated API access. Validate token signature, issuer, audience, expiration, tenant `tid`, configured allowed user `oid`, and required delegated scope in `scp`.
- Deny access when required configuration or claims are missing. Single-tenant sign-in must not grant access to every tenant user.
- Keep identifiers in configuration and secrets out of source control and chat. Use local user-secrets only if secrets are needed.

## Scope Boundaries

- The approved additive SPA uses React, strict TypeScript, Vite, MUI/icons, Emotion, React Router, MSAL React/browser, and a shared authenticated Axios client.
- Defer deployment, infrastructure, reminders, scheduling, uploads, and multi-user features unless the user changes the scope.
- Keep frontend data live-only and fail closed on identity/configuration errors. Do not add mock fallbacks, seeded identities, or local login endpoints. Cosmos DB, Azure Key Vault, and Azure hosting are not required.
- The copied skills and CI workflow may reference nonexistent projects or inherited deployment targets. Verify paths, tools, and repository targets before invoking them; do not publish or deploy through an unadapted workflow.

## Validation and Documentation

- Keep changes focused and preserve existing user changes.
- For issue-work commit and push requests, use the [commit-and-push skill](skills/commit-and-push/SKILL.md) to include the verified issue reference.
- Use actual project paths and installed tooling once source projects exist. Do not claim a test harness or validation configuration exists without checking.
- Cover validation, persistence and history, pagination, and authorization denial cases with focused tests as these behaviors are implemented.
- Record confirmed decisions and setup guidance in `docs/` as needed; distinguish proposed behavior from approved requirements.
- Run the smallest relevant checks and report what passed, failed, or could not run.