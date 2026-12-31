using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Security;
using Eklee.HomeMaintenance.Services;
using Eklee.HomeMaintenance.Telemetry;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Eklee.HomeMaintenance;

public static class Extensions
{
    public static IServiceCollection AddHomeMaintenance(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        if (!string.IsNullOrWhiteSpace(configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        {
            services.AddHttpContextAccessor();
            services.AddOpenTelemetry().WithTracing(builder => builder.AddProcessor(new HealthCheckActivityProcessor()));
            services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
                options.EnrichWithHttpRequest = (activity, request) =>
                    activity.SetCustomProperty(HealthCheckActivityProcessor.RequestProperty, request.IsHealthCheck()));
            services.AddApplicationInsightsTelemetry(options => options.EnableTraceBasedLogsSampler = false);
            var loggerRegistration = services.Single(descriptor => descriptor.ServiceType == typeof(ILoggerProvider) &&
                descriptor.ImplementationFactory is Func<IServiceProvider, OpenTelemetryLoggerProvider>);
            var loggerFactory = (Func<IServiceProvider, OpenTelemetryLoggerProvider>)loggerRegistration.ImplementationFactory!;
            services.Remove(loggerRegistration);
            services.AddSingleton<ILoggerProvider>(provider => new HealthCheckLoggerProvider(
                loggerFactory(provider), provider.GetRequiredService<IHttpContextAccessor>()));
            var serviceName = configuration["OTEL_SERVICE_NAME"];
            services.AddOpenTelemetry().ConfigureResource(resource => resource.AddService(
                string.IsNullOrWhiteSpace(serviceName) ? "eklee-home-maintenance" : serviceName));
        }
        services.AddControllers().ConfigureApiBehaviorOptions(options =>
        {
            options.InvalidModelStateResponseFactory = _ => new BadRequestObjectResult(
                Envelope(ErrorCode.BAD_REQUEST, "The request could not be parsed."));
            options.SuppressMapClientErrors = true;
        });
        services.AddOpenApi();
        services.AddSingleton<IValidator<ActivityRequest>, ActivityRequestValidator>();
        services.AddSingleton<IValidator<EquipmentRequest>, EquipmentRequestValidator>();
        services.AddSingleton<IValidator<MaintenanceEntryRequest>, MaintenanceEntryRequestValidator>();
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<IConfiguration>();
            return new SqliteDatabase(settings.GetConnectionString("HomeMaintenance"),
                provider.GetRequiredService<IHostEnvironment>().ContentRootPath,
                logger: provider.GetRequiredService<ILogger<SqliteDatabase>>(),
                devMode: string.Equals(settings["DEV_MODE"], "true", StringComparison.OrdinalIgnoreCase));
        });
        services.AddScoped<IActivityService, ActivityService>();
        services.AddScoped<EquipmentService>();
        services.AddScoped<IMaintenanceEntryService, MaintenanceEntryService>();
        services.AddScoped<AccessRequestService>();
        services.AddScoped<IntegrationKeyService>();
        services.AddSingleton<BackupSasSettings>();
        services.AddScoped<IDatabaseBackupStore, AzureDatabaseBackupStore>();
        services.AddSingleton(BackupApplicationVersion.FromReleaseManifest());
        services.AddSingleton<JobExecutionGate>();
        services.AddScoped<DatabaseBackupService>();
        services.AddSingleton<ReminderSettingsService>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<JobsService>();
        services.AddHostedService<ReminderScheduler>();
        services.AddScoped<IJobHandler, EmailReminderJob>();
        services.AddSingleton<IReminderMailer, ReminderMailer>();
        services.Configure<EntraOptions>(configuration.GetSection(EntraOptions.SectionName));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddScheme<AuthenticationSchemeOptions, IntegrationKeyAuthenticationHandler>(IntegrationKeyAuthenticationHandler.SchemeName, null)
            .AddPolicyScheme(IntegrationKeyAuthenticationHandler.ReadScheme, null, options =>
                options.ForwardDefaultSelector = context => IntegrationKeyAuthenticationHandler.IsIntegrationCredential(context.Request)
                    ? IntegrationKeyAuthenticationHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme);
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<IOptions<EntraOptions>>((options, configured) =>
        {
            var entra = configured.Value;
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = true;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.Zero,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            };
            if (entra.IsConfigured)
            {
                var authority = $"https://login.microsoftonline.com/{Guid.Parse(entra.TenantId):D}/v2.0";
                options.Authority = authority;
                options.TokenValidationParameters.ValidIssuer = authority;
                options.TokenValidationParameters.ValidAudience = entra.Audience;
            }
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (!entra.IsConfigured)
                    {
                        context.Fail("Authentication is not configured.");
                    }
                    return Task.CompletedTask;
                },
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    context.Response.StatusCode = 401;
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    await context.Response.WriteAsJsonAsync(Envelope(ErrorCode.UNAUTHORIZED, "Authentication is required."),
                        context.HttpContext.RequestAborted);
                },
                OnForbidden = context =>
                {
                    context.Response.StatusCode = 403;
                    return context.Response.WriteAsJsonAsync(Envelope(ErrorCode.FORBIDDEN, "Access is denied."),
                        context.HttpContext.RequestAborted);
                }
            };
        });
        services.AddScoped<IAuthorizationHandler, SingleUserAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, DelegatedIdentityAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, AdminAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, SchedulerAuthorizationHandler>();
        services.AddAuthorization(options =>
        {
            var policy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().AddRequirements(new SingleUserRequirement()).Build();
            options.AddPolicy(SingleUserRequirement.PolicyName, policy);
            foreach (var permission in new[] { IntegrationReadRequirement.Activities, IntegrationReadRequirement.MaintenanceEntries })
            {
                options.AddPolicy(permission, new AuthorizationPolicyBuilder(IntegrationKeyAuthenticationHandler.ReadScheme)
                    .RequireAuthenticatedUser().AddRequirements(new IntegrationReadRequirement(permission)).Build());
            }
            options.AddPolicy(DelegatedIdentityRequirement.PolicyName, new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().AddRequirements(new DelegatedIdentityRequirement()).Build());
            options.AddPolicy(AdminRequirement.PolicyName, new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().AddRequirements(new AdminRequirement()).Build());
            options.AddPolicy(SchedulerRequirement.PolicyName, new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().AddRequirements(new SchedulerRequirement()).Build());
            options.FallbackPolicy = policy;
        });
        return services;
    }

    public static ErrorEnvelope Envelope(ErrorCode code, string message, object? details = null)
    {
        return new ErrorEnvelope(new ApiError(code.ToString(), message, details));
    }

    public static WebApplication UseHomeMaintenance(this WebApplication app)
    {
        var hasContainerAppsIngress = !string.IsNullOrWhiteSpace(app.Configuration["CONTAINER_APP_REVISION"]) &&
            app.Configuration["CONTAINER_APP_PORT"] == "8080";
        app.Use(async (context, next) =>
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.TryAdd("Cache-Control", "no-store");
                headers["Referrer-Policy"] = "same-origin";
                headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; connect-src 'self' https://login.microsoftonline.com; frame-src https://login.microsoftonline.com; form-action 'self' https://login.microsoftonline.com; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
                var isIngressHttps = hasContainerAppsIngress && context.Connection.LocalPort == 8080 &&
                    string.Equals(context.Request.Headers["X-Forwarded-Proto"], "https", StringComparison.Ordinal);
                if ((context.Request.IsHttps || isIngressHttps) && !app.Environment.IsDevelopment())
                {
                    headers.StrictTransportSecurity = "max-age=31536000";
                }
                return Task.CompletedTask;
            });
            try
            {
                await next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                context.Abort();
            }
            catch (Exception exception) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                if (exception is ApiException error)
                {
                    context.Response.StatusCode = error.StatusCode;
                    await context.Response.WriteAsJsonAsync(Envelope(error.Code, error.Message, error.Details), context.RequestAborted);
                }
                else
                {
                    app.Logger.LogError(exception, "An API operation failed. Trace identifier: {TraceIdentifier}", context.TraceIdentifier);
                    context.Response.StatusCode = 500;
                    await context.Response.WriteAsJsonAsync(Envelope(ErrorCode.INTERNAL_ERROR, "An unexpected error occurred."),
                        context.RequestAborted);
                }
            }
            finally
            {
                if (!context.Request.IsHealthCheck() || context.Response.StatusCode != StatusCodes.Status200OK ||
                    context.RequestAborted.IsCancellationRequested)
                {
                    app.Logger.LogInformation("HTTP {Method} completed with {StatusCode} in {ElapsedMilliseconds} ms. Trace identifier: {TraceIdentifier}",
                        context.Request.Method, context.Response.StatusCode,
                        System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, context.TraceIdentifier);
                }
            }
        });
        app.UseStatusCodePages(async status =>
        {
            var response = status.HttpContext.Response;
            if (response.StatusCode == 415)
            {
                response.StatusCode = 400;
            }
            var (code, message) = response.StatusCode switch
            {
                401 => (ErrorCode.UNAUTHORIZED, "Authentication is required."),
                403 => (ErrorCode.FORBIDDEN, "Access is denied."),
                404 => (ErrorCode.NOT_FOUND, "The requested route was not found."),
                503 => (ErrorCode.SERVICE_UNAVAILABLE, "The service is unavailable."),
                >= 500 => (ErrorCode.INTERNAL_ERROR, "An unexpected error occurred."),
                _ => (ErrorCode.BAD_REQUEST, "The request could not be processed.")
            };
            await response.WriteAsJsonAsync(Envelope(code, message), status.HttpContext.RequestAborted);
        });
        app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"), branch =>
            branch.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = file =>
                {
                    if (file.Context.Request.Path.StartsWithSegments("/assets") &&
                        file.Context.Response.StatusCode is StatusCodes.Status200OK or
                            StatusCodes.Status206PartialContent or StatusCodes.Status304NotModified)
                    {
                        file.Context.Response.Headers.CacheControl = "public, no-cache";
                    }
                }
            }));
        app.UseRouting();
        var indexFile = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is not null)
            {
                await next(context);
                return;
            }
            var request = context.Request;
            if (indexFile.Exists && !request.Path.StartsWithSegments("/api") &&
                !request.Path.StartsWithSegments("/assets") && !Path.HasExtension(request.Path.Value?.TrimEnd('/')) &&
                (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) &&
                request.GetTypedHeaders().Accept.Any(media => media.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) &&
                    media.Quality.GetValueOrDefault(1) > 0))
            {
                await Results.File(indexFile.CreateReadStream(), "text/html").ExecuteAsync(context);
                return;
            }
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().AllowAnonymous();
        }
        return app;
    }

    public static bool IsHealthCheck(this HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && IsHealthCheckPath(request.Path.Value);

    public static bool IsHealthCheckPath(string? path) =>
        string.Equals(path?.TrimEnd('/'), "/api/health", StringComparison.OrdinalIgnoreCase);

    public static void ValidateRequest<T>(this IValidator<T> validator, T request)
    {
        var result = validator.Validate(request);
        if (!result.IsValid)
        {
            throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The request failed validation.",
                result.Errors.Select(error => new { field = error.PropertyName, message = error.ErrorMessage }).ToArray());
        }
    }

    public static int ValidatePagination(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid pagination bounds.");
        }
        try
        {
            return checked((page - 1) * pageSize);
        }
        catch (OverflowException)
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "Pagination exceeds supported bounds.");
        }
    }

    public static void ValidateId(long id)
    {
        if (id <= 0)
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "Identifiers must be positive integers.");
        }
    }
}