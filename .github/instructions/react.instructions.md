---
description: 'React and TypeScript guidance for the approved home maintenance SPA'
applyTo: '**/*.ts, **/*.tsx'
---

## React Application Development

- Apply these rules to the approved React TypeScript Vite frontend in `Eklee.HomeMaintenance.UI`.
- Use MUI/icons and Emotion, React Router, MSAL React/browser, and the shared authenticated Axios client. Preserve the existing API and SQLite contracts.
- For non-React TypeScript files, follow their owning tooling and nearby conventions rather than React-specific rules.

## React Instructions
- Use APIs supported by the selected React version.
- Prefer functional components, hooks, and TypeScript-first designs.
- Preserve the selected frontend stack once it exists; do not assume the source repository's dependencies are installed or required.
- Explain non-obvious auth, async, and state-management decisions so the next
  maintainer understands why the pattern exists.

## General Instructions
- Make only high confidence suggestions when reviewing code changes.
- Keep components focused and compose behavior from hooks, providers, and
  service functions.
- Prefer changes that fit the existing architecture instead of introducing new
  libraries or parallel abstractions.
- Handle loading, error, empty, and access-denied states explicitly.
- Do not hardcode API endpoints, tenant identifiers, redirect URIs, or other
  environment-specific values.

## Project Setup and Structure

- Use the actual frontend project layout once approved; do not assume existing pages, providers, services, or configuration files.
- Separate route-level views, shared components, authentication, API services, and contracts according to the selected architecture.

## Component Architecture

- Use functional components exclusively.
- Prefer named exports for components and hooks unless the surrounding file
  already uses a default export for framework integration.
- Keep components small enough that loading state, data fetching, and UI event
  handling remain understandable without excessive indirection.
- Extract repeated view logic into shared components or hooks when duplication
  is real, not hypothetical.
- Document exported contracts when their purpose or constraints are not obvious.

## TypeScript and Type Safety

- Write React code in TypeScript and honor the actual compiler settings; prefer strict checking when initializing an approved frontend.
- Prefer `import type` for type-only imports.
- Keep API contracts centralized in the selected shared types location and reuse them across
  pages, components, and services.
- Avoid `any`, broad type assertions, and loosely typed event handlers.
- Type HTTP requests and responses using the selected client's supported patterns.
- Use discriminated unions, narrow helper functions, and precise nullable types
  instead of broad runtime checks.

## State Management and Context

- Use local component state for local UI behavior.
- Use Context only for cross-cutting state that must be shared broadly across
  the app, such as the current user's access information.
- Reuse shared authentication state once implemented; API authorization remains authoritative and must enforce the single-user policy.
- Do not introduce Redux, Zustand, MobX, or another global state library unless
  the user explicitly asks for that architectural shift.
- Prefer derived state over duplicated state whenever a value can be computed
  from existing props or state.

## Routing and Navigation

- Use the selected routing library for client-side navigation.
- Keep route definitions centralized according to that library's conventions.
- Gate routes with a shared authenticated and access-denied flow rather than
  duplicating authorization checks in multiple layers.
- Use the selected router's redirect API and prefer declarative routing over
  imperative navigation when either approach is equally clear.
- Keep unknown-route handling explicit.

## Authentication and Authorization

- If MSAL is selected, initialize it and await redirect handling before rendering the React tree so
  account and token state are ready on first render.
- Keep token acquisition inside the shared authenticated HTTP layer instead of adding
  ad hoc token logic to individual components.
- If MSAL React is selected, use its supported templates, hooks, and providers.
- Do not manually persist tokens in browser storage or custom caches; use the selected authentication library's supported secure configuration.
- Explain why login redirect or silent token acquisition logic exists whenever
  the control flow is not obvious.

## API and Service Layer

- Keep HTTP calls in shared services instead of embedding fetch logic inside page
  components.
- Reuse the selected shared HTTP client so authentication, headers, and
  base URL behavior stay consistent.
- Type every service response and request payload explicitly.
- URL-encode path parameters with `encodeURIComponent` before interpolating them
  into endpoint URLs.
- Keep service functions focused on transport and response typing. UI messaging,
  dialog state, and layout behavior belong in components.
- When the backend exposes optimistic concurrency data such as ETags, preserve
  that contract rather than bypassing it.

## Async Effects and Data Fetching

- Keep asynchronous logic predictable and explicit.
- When a component fetches data inside `useEffect`, clean up with a cancellation
  guard so state is not updated after unmount.
- Represent loading, success, and failure states explicitly in component state.
- Prefer small helper functions and service calls over large inline async blocks
  in JSX-heavy files.
- Handle expected authorization failures, such as HTTP 403, with typed guards or
  narrow helper functions instead of generic error text.

## MUI, Layout, and Responsive Design

- Use the selected MUI component library and shared layout patterns.
- If MUI is selected, centralize its theme and use its supported theming and responsive APIs.
- Reuse shared navigation, dialogs, alerts, and data display components where matching patterns exist.
- Keep mobile and desktop behavior intentionally designed rather than relying on
  accidental layout wrapping.

## Forms and User Feedback

- Keep form state local to the feature unless it must be shared across screens.
- Choose editing flows appropriate to the maintenance workflow and selected design system.
- Validate user input before submitting requests and surface actionable error
  messages.
- Use the selected design system's feedback patterns for transient success or failure messages.
- Reset stale success and error messages when a new interaction begins.

## Error Handling and Resilience

- Handle expected error cases explicitly and keep fallback UI understandable.
- Use narrow error helpers when distinguishing between authorization failures,
  validation errors, and unexpected API failures.
- Avoid swallowing exceptions silently.
- Preserve user progress where practical instead of resetting the full screen for
  recoverable errors.
- When a failure path depends on authentication state, explain the behavior in
  comments so future changes do not reintroduce login races.

## Configuration and Environment Management

- Centralize frontend configuration using the selected build tool's supported mechanisms.
- Browser configuration is public; never place secrets in build-time or runtime frontend values.
- Do not hardcode backend URLs, Entra application identifiers, or redirect URIs
  inside components or services.
- Use `VITE_*` only if Vite is selected; do not assume runtime configuration globals exist.

## Security

- Treat all data from APIs and user input as untrusted.
- Prefer React's default escaped rendering and avoid
  `dangerouslySetInnerHTML` unless the user explicitly requires sanitized HTML.
- Keep authentication and authorization logic centralized in the selected authentication
  and API layers.
- Never hardcode secrets, tokens, or confidential environment values in the UI.
- Use HTTPS endpoints in configuration and preserve secure redirect flows.
- When rendering links or URLs derived from data, validate intent and avoid
  introducing open redirect or script injection behavior.

## Testing

- Include test coverage for critical user flows when a frontend test harness is
  present or when adding one is part of the requested work.
- Prioritize tests around authentication boundaries, role-gated routes, form
  submission behavior, service integration boundaries, and error states.
- Prefer component and behavior-focused tests over implementation-detail tests.
- When proposing a new test stack for the UI, favor tools that fit the Vite and
  React ecosystem, such as Vitest and React Testing Library.
- Keep mocks narrow and realistic, especially around authentication and API responses.

## Performance Optimization

- Keep renders cheap by colocating state, avoiding unnecessary shared state, and
  only memoizing when there is a clear benefit.
- Do not add `useMemo` or `useCallback` by default. Use them when referential
  stability or measured rendering cost justifies the extra complexity.
- Use `useCallback` for handlers that are passed deeply or relied upon by child
  optimizations.
- Consider `startTransition` or `useDeferredValue` when a user interaction must
  stay responsive during expensive UI updates.
- Keep large table and list views efficient by reusing the selected library's patterns and
  avoiding repeated data reshaping during render.

## Documentation and Maintainability

- Explain architectural decisions alongside code examples so users understand why
  a pattern is preferred.
- Write comments that explain intent, race-condition avoidance, or security
  constraints rather than narrating obvious syntax.
- Keep naming clear and domain-oriented across pages, services, hooks, and
  types.
- When introducing a new pattern, show how it fits with the existing app instead
  of presenting it in isolation.