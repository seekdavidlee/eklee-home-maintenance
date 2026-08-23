using System.Text.Json.Serialization;
using HomeMaintenance.Api.Auth;
using HomeMaintenance.Api.Endpoints;
using HomeMaintenance.Api.Services;
using HomeMaintenance.Api.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<MaintenanceOptions>(builder.Configuration.GetSection("Maintenance"));
builder.Services.Configure<StorageOptions>(options =>
{
	options.StorageUri = builder.Configuration["StorageUri"];
	options.ContainerName = builder.Configuration["StorageContainerName"] ?? "maintenance";
});
builder.Services.ConfigureHttpJsonOptions(options =>
	options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IStatusCalculator, StatusCalculator>();
builder.Services.AddSingleton<BlobMaintenanceStore>();
builder.Services.AddSingleton<IMaintenanceStore>(services =>
	services.GetRequiredService<BlobMaintenanceStore>());

var tenantId = builder.Configuration["AzureAd:TenantId"];
var clientId = builder.Configuration["AzureAd:ClientId"];
var instance = builder.Configuration["AzureAd:Instance"] ?? "https://login.microsoftonline.com/";
var audience = builder.Configuration["AzureAd:Audience"] ?? $"api://{clientId}";
builder.Services
	.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
	.AddJwtBearer(options =>
{
	options.MapInboundClaims = false;
	if (!string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(clientId))
	{
		options.Authority = $"{instance.TrimEnd('/')}/{tenantId}/v2.0";
		options.TokenValidationParameters = new TokenValidationParameters
		{
			ValidAudiences = new[] { audience, clientId },
			ValidateIssuer = true
		};
	}
});

builder.Services.AddAuthorizationBuilder()
	.AddPolicy("SingleUser", policy =>
		policy.RequireAuthenticatedUser().AddRequirements(new AllowedUserRequirement()));
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler,
	AllowedUserAuthorizationHandler>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
	app.UseSwagger();
	app.UseSwaggerUI();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/healthz");
app.MapTaskEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
