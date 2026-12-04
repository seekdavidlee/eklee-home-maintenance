---
description: 'C# 14 and .NET 10 conventions for the Eklee.HomeMaintenance API'
applyTo: '**/*.cs'
---

## C# Development

## C# Instructions
- Target .NET 10 and C# 14; use features that improve clarity rather than upgrading language versions independently.
- Add comments only for non-obvious intent or constraints; do not narrate each function.

## General Instructions
- Make only high confidence suggestions when reviewing code changes.
- Write code with good maintainability practices, including comments on why certain design decisions were made.
- Handle edge cases and write clear exception handling.
- Add dependencies only when required and document non-obvious choices.

## Code Organization

- Place shared static helper and extension methods in a dedicated `Extensions.cs` file rather than duplicating them across individual classes.

## Naming Conventions

- Follow PascalCase for component names, method names, and public members.
- Use camelCase for private fields and local variables.
- Prefix interface names with "I" (e.g., IUserService).

## Formatting

- Follow `.editorconfig` when present and match nearby code otherwise.
- Prefer file-scoped namespace declarations and single-line using directives.
- Insert a newline before the opening curly brace of any code block (e.g., after `if`, `for`, `while`, `foreach`, `using`, `try`, etc.).
- Ensure that the final return statement of a method is on its own line.
- Use pattern matching and switch expressions wherever possible.
- Use `nameof` instead of string literals when referring to member names.
- Add XML documentation for public contracts when needed; avoid boilerplate comments on every public member.

## Project Setup and Structure

- Use the planned `Eklee.HomeMaintenance` API project name and target `net10.0`.
- Explain the purpose of each generated file and folder to build understanding of the project structure.
- Use Controllers, Models, Services, Program.cs, and Extensions.cs; keep HTTP handling separate from domain and persistence logic.
- Show proper separation of concerns with models, services, and data access layers.
- Explain the Program.cs and configuration system in ASP.NET Core 10 including environment-specific settings.

## Nullable Reference Types

- Declare variables non-nullable, and check for `null` at entry points.
- Always use `is null` or `is not null` instead of `== null` or `!= null`.
- Trust the C# null annotations and don't add null checks when the type system says a value cannot be null.

## Data Access Patterns

- Use SQLite through Microsoft.Data.Sqlite and parameterized SQL; do not use EF Core, Dapper, or another ORM.
- Initialize and version the schema explicitly without automatic seed data.
- Dispose connections, commands, and readers reliably and keep transactions short.
- Enable foreign-key enforcement on each connection and preserve maintenance history.
- Bound result sets and use indexes appropriate to the implemented query patterns.

## Authentication and Authorization

- Guide users through implementing authentication using JWT Bearer tokens.
- Explain OAuth 2.0 and OpenID Connect concepts as they relate to ASP.NET Core.
- Require a shared policy checking the configured tenant `tid`, allowed user `oid`, and delegated scope in `scp` after standard JWT validation.
- Demonstrate integration with Microsoft Entra ID (formerly Azure AD).
- Deny access when required configuration or claims are missing; tenant membership alone is insufficient.

## Validation and Error Handling

- Guide the implementation of model validation using data annotations and FluentValidation.
- Explain the validation pipeline and how to customize validation responses.
- Demonstrate a global exception handling strategy using middleware.
- Show how to create consistent error responses across the API.
- Explain problem details (RFC 9457) implementation for standardized error responses.

## API Versioning and Documentation

- Guide users through implementing and explaining API versioning strategies.
- Demonstrate Swagger/OpenAPI implementation with proper documentation.
- Show how to document endpoints, parameters, responses, and authentication.
- Document controller-based contracts; add versioning only when required.
- Guide users on creating meaningful API documentation that helps consumers.

## Logging and Monitoring

- Guide the implementation of structured logging using Serilog or other providers.
- Explain the logging levels and when to use each.
- Demonstrate integration with Application Insights for telemetry collection.
- Show how to implement custom telemetry and correlation IDs for request tracking.
- Explain how to monitor API performance, errors, and usage patterns.

## Testing

- Always include test cases for critical paths of the application.
- Guide users through creating unit tests.
- Do not emit "Act", "Arrange" or "Assert" comments.
- Copy existing style in nearby files for test method names and capitalization.
- Explain integration testing approaches for API endpoints.
- Demonstrate how to mock dependencies for effective testing.
- Show how to test authentication and authorization logic.
- Explain test-driven development principles as applied to API development.

## Performance Optimization

- Guide users on implementing caching strategies (in-memory, distributed, response caching).
- Explain asynchronous programming patterns and why they matter for API performance.
- Demonstrate pagination, filtering, and sorting for large data sets.
- Show how to implement compression and other performance optimizations.
- Explain how to measure and benchmark API performance.

## Scope Boundaries

- Initial implementation is API-only; deployment and infrastructure are deferred.
- Consult the [README](../../README.md) and [API reference](../../docs/api.md) for current behavior, and do not implement unanswered proposals as approved requirements.
- Verify project and test paths before using copied skills or workflow commands.