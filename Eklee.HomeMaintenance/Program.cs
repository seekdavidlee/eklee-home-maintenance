using Eklee.HomeMaintenance;
using Eklee.HomeMaintenance.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);
var app = builder.Build();
await app.Services.GetRequiredService<SqliteDatabase>().InitializeAsync();
app.UseHomeMaintenance();
app.Run();

public partial class Program;