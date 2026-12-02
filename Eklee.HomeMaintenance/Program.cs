using Eklee.HomeMaintenance;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);
var app = builder.Build();
app.UseHomeMaintenance();
app.Run();

public partial class Program;