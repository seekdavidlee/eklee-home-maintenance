using Eklee.HomeMaintenance;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;

if (args.Length > 0 && args[0] == "offline-restore")
{
	if (args.Length != 5 || args[4] != "--writers-stopped")
	{
		Console.Error.WriteLine("Usage: offline-restore <backup-file> <backup-version> <database-file> --writers-stopped");
		Environment.ExitCode = 1;
		return;
	}
	try
	{
		var preserved = await OfflineDatabaseRecovery.RestoreAsync(args[1], args[3], args[2],
			BackupApplicationVersion.FromReleaseManifest(), true);
		Console.WriteLine(preserved is null ? "Database restored; no previous database existed." : $"Database restored. Previous file: {preserved}");
	}
	catch (Exception exception) when (exception is ApiException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
	{
		Console.Error.WriteLine($"Recovery failed: {exception.Message}");
		Environment.ExitCode = 1;
	}
	return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);
var app = builder.Build();
await app.Services.GetRequiredService<SqliteDatabase>().InitializeAsync();
app.UseHomeMaintenance();
app.Run();

public partial class Program;