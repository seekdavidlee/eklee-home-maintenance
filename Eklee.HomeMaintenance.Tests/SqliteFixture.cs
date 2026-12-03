using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Tests;

public sealed class SqliteFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "home-maintenance-tests", Guid.NewGuid().ToString("N"));
    public string ConnectionString => $"Data Source={Path.Combine(Root, "data", "test.db")};Foreign Keys=True;Default Timeout=1;Pooling=False";
    public SqliteDatabase Database { get; }
    public ActivityService Activities { get; }
    public MaintenanceEntryService Entries { get; }

    public SqliteFixture()
    {
        Directory.CreateDirectory(Root);
        Database = new SqliteDatabase("Data Source=data/test.db", Root, 1);
        Database.InitializeAsync().GetAwaiter().GetResult();
        Activities = new ActivityService(Database, new ActivityRequestValidator());
        Entries = new MaintenanceEntryService(Database, new MaintenanceEntryRequestValidator());
    }

    public async Task<SqliteConnection> OpenAsync()
    {
        await Database.HealthAsync();
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public static async Task<ApiException> ErrorAsync(int status, Func<Task> action)
    {
        var exception = await Assert.ThrowsAsync<ApiException>(action);
        Assert.Equal(status, exception.StatusCode);
        return exception;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}