using System.Globalization;
using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

public interface IJobHandler
{
    string Name { get; }
    Task<JobOutcome> RunAsync(DateTimeOffset started, CancellationToken cancellationToken);
}

public sealed record JobOutcome(string Status, string Message);

public sealed class JobsService(SqliteDatabase database, ReminderSettingsService settings, IEnumerable<IJobHandler> handlers,
    TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<JobsService> logger, JobExecutionGate jobs)
{
    internal static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    public Task<IReadOnlyList<JobExecution>> RunAsync(string trigger) => RunAsync(trigger, inContainer: false);

    public Task<IReadOnlyList<JobExecution>> RunInContainerAsync() => RunAsync("Scheduled", inContainer: true);

    private async Task<IReadOnlyList<JobExecution>> RunAsync(string trigger, bool inContainer)
    {
        settings.RequireEnabled();
        using var execution = jobs.EnterJob();
        using var runBudget = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
        runBudget.CancelAfter(TimeSpan.FromSeconds(210));
        var token = runBudget.Token;
        if (trigger == "Scheduled")
        {
            var scheduler = await settings.GetSchedulerAsync(token);
            if (inContainer && !scheduler.Enabled) return [];
            if (!inContainer && scheduler.Enabled)
                throw new ApiException(409, ErrorCode.CONFLICT, "The in-container scheduler is enabled.");
        }
        var results = new List<JobExecution>();
        foreach (var handler in handlers)
        {
            var started = clock.GetUtcNow();
            var id = await database.ExecuteAsync(async connection =>
            {
                using var command = SqliteDatabase.Command(connection, null, """
                    INSERT INTO JobExecutions (Name, Trigger, StartedAt, Status)
                    VALUES ($name, $trigger, $started, 'Running') RETURNING Id;
                    """, ("$name", handler.Name), ("$trigger", trigger), ("$started", Stamp(started)));
                return Convert.ToInt64(await command.ExecuteScalarAsync(token));
            }, token);
            JobOutcome outcome;
            try
            {
                token.ThrowIfCancellationRequested();
                outcome = await handler.RunAsync(started, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                outcome = new("Failed", "The job was interrupted or exceeded its time limit.");
            }
            catch (Exception exception)
            {
                logger.LogError("Job execution {ExecutionId} failed ({FailureType}).", id, exception.GetType().Name);
                outcome = new("Failed", "The job could not complete.");
            }
            var finished = clock.GetUtcNow();
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            await database.ExecuteAsync(async connection =>
            {
                using var command = SqliteDatabase.Command(connection, null, """
                    UPDATE JobExecutions SET FinishedAt = $finished, Status = $status, Outcome = $outcome WHERE Id = $id;
                    """, ("$id", id), ("$finished", Stamp(finished)), ("$status", outcome.Status), ("$outcome", outcome.Message));
                return await command.ExecuteNonQueryAsync(cleanup.Token);
            }, cleanup.Token);
            results.Add(new(id, handler.Name, trigger, started, finished, outcome.Status, outcome.Message));
        }
        return results;
    }

    public Task<PagedResult<JobExecution>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        settings.RequireEnabled();
        var offset = Extensions.ValidatePagination(page, pageSize);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var count = SqliteDatabase.Command(connection, transaction, "SELECT COUNT(*) FROM JobExecutions;");
            var total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
            using var command = SqliteDatabase.Command(connection, transaction, """
                SELECT Id, Name, Trigger, StartedAt, FinishedAt, Status, Outcome FROM JobExecutions
                ORDER BY Id DESC LIMIT $limit OFFSET $offset;
                """, ("$limit", pageSize), ("$offset", offset));
            var items = new List<JobExecution>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    items.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                        DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
                        reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                        reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
                }
            }
            transaction.Commit();
            return new PagedResult<JobExecution>(items, page, pageSize, total);
        }, cancellationToken);
    }

    internal static string Stamp(DateTimeOffset timestamp) => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}