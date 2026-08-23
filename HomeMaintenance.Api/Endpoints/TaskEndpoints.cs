using HomeMaintenance.Api.Models;
using HomeMaintenance.Api.Services;
using HomeMaintenance.Api.Storage;

namespace HomeMaintenance.Api.Endpoints;

public static class TaskEndpoints
{
    public static IEndpointRouteBuilder MapTaskEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/tasks")
            .RequireAuthorization("SingleUser");

        group.MapGet("/", GetTasksAsync);
        group.MapPost("/", CreateTaskAsync);
        group.MapGet("/{id:guid}", GetTaskAsync);
        group.MapPut("/{id:guid}", UpdateTaskAsync);
        group.MapDelete("/{id:guid}", DeleteTaskAsync);
        group.MapGet("/{id:guid}/logs", GetLogsAsync);
        group.MapPost("/{id:guid}/logs", CreateLogAsync);

        return endpoints;
    }

    private static async Task<IResult> GetTasksAsync(
        IMaintenanceStore store,
        IStatusCalculator statusCalculator,
        CancellationToken cancellationToken)
    {
        var tasks = await store.GetTasksAsync(cancellationToken);
        return Results.Ok(tasks.Select(task => ToResponse(task, statusCalculator.Calculate(task))));
    }

    private static async Task<IResult> CreateTaskAsync(
        CreateMaintenanceTaskRequest request,
        IMaintenanceStore store,
        IStatusCalculator statusCalculator,
        CancellationToken cancellationToken)
    {
        var validationError = Validate(request.Name, request.Interval);
        if (validationError is not null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["request"] = [validationError] });
        }

        var now = DateTimeOffset.UtcNow;
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description,
            Category = request.Category,
            Interval = request.Interval,
            IsActive = request.IsActive,
            CustomFields = request.CustomFields ?? [],
            CreatedUtc = now,
            UpdatedUtc = now
        };

        task = await store.CreateTaskAsync(task, cancellationToken);
        return Results.Created($"/api/tasks/{task.Id:D}", ToResponse(task, statusCalculator.Calculate(task)));
    }

    private static async Task<IResult> GetTaskAsync(
        Guid id,
        IMaintenanceStore store,
        IStatusCalculator statusCalculator,
        CancellationToken cancellationToken)
    {
        var task = await store.GetTaskAsync(id, cancellationToken);
        return task is null
            ? Results.NotFound()
            : Results.Ok(ToResponse(task, statusCalculator.Calculate(task)));
    }

    private static async Task<IResult> UpdateTaskAsync(
        Guid id,
        UpdateMaintenanceTaskRequest request,
        HttpRequest httpRequest,
        IMaintenanceStore store,
        IStatusCalculator statusCalculator,
        CancellationToken cancellationToken)
    {
        var validationError = Validate(request.Name, request.Interval);
        if (validationError is not null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["request"] = [validationError] });
        }

        var etag = httpRequest.Headers.IfMatch.ToString().Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(etag))
        {
            return Results.StatusCode(StatusCodes.Status428PreconditionRequired);
        }

        var task = await store.GetTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return Results.NotFound();
        }

        task.Name = request.Name.Trim();
        task.Description = request.Description;
        task.Category = request.Category;
        task.Interval = request.Interval;
        task.IsActive = request.IsActive;
        task.CustomFields = request.CustomFields ?? [];
        task.UpdatedUtc = DateTimeOffset.UtcNow;

        if (task.ETag is null || !string.Equals(task.ETag, etag, StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }

        if (!await store.UpdateTaskAsync(task, etag, cancellationToken))
        {
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }

        return Results.Ok(ToResponse(task, statusCalculator.Calculate(task)));
    }

    private static async Task<IResult> DeleteTaskAsync(
        Guid id,
        IMaintenanceStore store,
        CancellationToken cancellationToken)
    {
        return await store.DeleteTaskAsync(id, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
    }

    private static async Task<IResult> GetLogsAsync(
        Guid id,
        IMaintenanceStore store,
        CancellationToken cancellationToken)
    {
        if (await store.GetTaskAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(await store.GetLogsAsync(id, cancellationToken));
    }

    private static async Task<IResult> CreateLogAsync(
        Guid id,
        CreateMaintenanceLogRequest request,
        IMaintenanceStore store,
        CancellationToken cancellationToken)
    {
        if (await store.GetTaskAsync(id, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var now = DateTimeOffset.UtcNow;
        var logEntry = new MaintenanceLogEntry
        {
            Id = Guid.NewGuid(),
            TaskId = id,
            CompletedUtc = request.CompletedUtc ?? now,
            Notes = request.Notes,
            CustomFields = request.CustomFields ?? [],
            CreatedUtc = now
        };

        var created = await store.CreateLogAsync(id, logEntry, cancellationToken);
        return created is null
            ? Results.Conflict("The task changed while the completion was being recorded.")
            : Results.Created($"/api/tasks/{id:D}/logs/{created.Id:D}", created);
    }

    private static string? Validate(string? name, MaintenanceInterval? interval)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            return "Name is required and must be 200 characters or fewer.";
        }

        if (interval is null || interval.Every <= 0)
        {
            return "Interval.Every must be greater than zero.";
        }

        if (!Enum.IsDefined(interval.Unit))
        {
            return "Interval.Unit is invalid.";
        }

        return null;
    }

    private static MaintenanceTaskResponse ToResponse(
        MaintenanceTask task,
        MaintenanceTaskStatus status) =>
        new(
            task.Id,
            task.Name,
            task.Description,
            task.Category,
            task.Interval,
            task.LastCompletedUtc,
            status.NextDueUtc,
            status.Status,
            task.IsActive,
            task.CustomFields,
            task.CreatedUtc,
            task.UpdatedUtc,
            task.ETag);
}

public sealed record MaintenanceTaskResponse(
    Guid Id,
    string Name,
    string? Description,
    string? Category,
    MaintenanceInterval Interval,
    DateTimeOffset? LastCompletedUtc,
    DateTimeOffset? NextDueUtc,
    MaintenanceStatus Status,
    bool IsActive,
    Dictionary<string, string> CustomFields,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string? ETag);
