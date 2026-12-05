---
description: 'Controller-based .NET 10 APIs with SQLite and single-user Entra authorization for Eklee.HomeMaintenance'
applyTo: '**/*.cs, **/appsettings*.json'
---

## ASP.NET REST API Development

## Instruction
- Guide users through building their first REST API using ASP.NET Core 10.
- Use controller-based endpoints for Eklee.HomeMaintenance; do not create parallel Minimal API implementations.
- Provide educational context for each implementation decision to help users understand the underlying concepts.
- Keep initial work API-only; frontend implementation and deployment are deferred.
- Focus on providing explanations alongside code examples rather than just implementing features.

## API Design Fundamentals

- Explain REST architectural principles and how they apply to ASP.NET Core APIs.
- Guide users in designing meaningful resource-oriented URLs and appropriate HTTP verb usage.
- Keep controllers focused on HTTP contracts and delegate domain and persistence logic to services.
- Explain status codes, content negotiation, and response formatting in the context of REST.
- Consult the [README](../../README.md) and [API reference](../../docs/api.md) for current behavior; do not treat unanswered proposals as approved contracts.

## Project Setup and Structure

- Guide users through creating a new ASP.NET Core 10 Web API project with the appropriate templates.
- Explain the purpose of each generated file and folder to build understanding of the project structure.
- Organize the API with Controllers, Models, Services, Program.cs, and Extensions.cs.
- Show proper separation of concerns with models, services, and data access layers.
- Explain the Program.cs and configuration system in ASP.NET Core 10 including environment-specific settings.

## Building Controller-Based APIs

- Guide the creation of RESTful controllers with proper resource naming and HTTP verb implementation.
- Explain attribute routing and its advantages over conventional routing.
- Demonstrate model binding, validation, and the role of [ApiController] attribute.
- Show how dependency injection works within controllers.
- Explain action return types (IActionResult, ActionResult<T>, specific return types) and when to use each.

## Data Access Patterns

- Use SQLite through Microsoft.Data.Sqlite with parameterized SQL. Do not use an ORM, including Entity Framework Core or Dapper.
- Initialize and version the schema explicitly; do not insert automatic seed data.
- Dispose connections, commands, and readers reliably; keep transactions short and enable foreign-key enforcement on each connection.
- Model generic user-defined maintenance activities and dated entries, not hardcoded household task types.
- Validate and bound pagination and filtering; use indexes for actual access patterns and preserve maintenance history.

## Authentication and Authorization

- Use Microsoft Entra JWT Bearer authentication with signature, issuer, audience, and expiration validation.
- Require the configured tenant `tid`, allowed user `oid`, and delegated API scope in `scp`; tenant membership alone does not authorize access.
- Deny access when required configuration or claims are missing. Protect maintenance endpoints with the shared authorization policy.
- Keep identifiers in configuration and use local user-secrets only when secrets are needed; never request secrets in chat.
- Test missing and incorrect tenant, user, and scope claims as well as invalid tokens.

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
- Add API versioning only when required; document the controller-based contracts with OpenAPI.
- Guide users on creating meaningful API documentation that helps consumers.

## Logging and Monitoring

- Guide the implementation of structured logging using Serilog or other providers.
- Explain the logging levels and when to use each.
- Demonstrate integration with Application Insights for telemetry collection.
- Show how to implement custom telemetry and correlation IDs for request tracking.
- Explain how to monitor API performance, errors, and usage patterns.

## Testing REST APIs

- Cover controller contracts, service validation, SQLite persistence and history, pagination, and authorization denial cases.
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

## Scope and Validation

- Deployment and infrastructure are deferred. Do not reuse the copied Key Vault pipeline as a working deployment for this project.
- Use the actual project and test paths after scaffolding; do not assume source files or test commands already exist.
- Run focused backend tests and build checks for API changes, and report checks that could not run.