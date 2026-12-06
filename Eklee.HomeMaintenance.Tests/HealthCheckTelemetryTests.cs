using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Eklee.HomeMaintenance.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Eklee.HomeMaintenance.Tests;

public sealed class HealthCheckTelemetryTests
{
    [Theory]
    [InlineData(true, 200, false, false)]
    [InlineData(true, 503, true, true)]
    [InlineData(true, 500, true, true)]
    [InlineData(true, 200, true, true)]
    [InlineData(false, 200, false, true)]
    [InlineData(false, 503, true, true)]
    public void RequestFilteringKeepsFailuresAndUnrelatedRequests(bool health, int status, bool error, bool exported)
    {
        using var source = new ActivitySource(nameof(RequestFilteringKeepsFailuresAndUnrelatedRequests));
        var capture = new ActivityCapture();
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name)
            .AddProcessor(new HealthCheckActivityProcessor()).AddProcessor(capture).Build();
        using (var activity = source.StartActivity("request", ActivityKind.Server)!)
        {
            activity.SetCustomProperty(HealthCheckActivityProcessor.RequestProperty, health);
            activity.SetTag("http.response.status_code", status);
            if (error)
            {
                activity.SetStatus(ActivityStatusCode.Error);
            }
        }
        Assert.Equal(exported, Assert.Single(capture.Decisions));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ChildSpansAreFilteredOnlyInsideHealthRequests(bool health, bool exported)
    {
        using var source = new ActivitySource(nameof(ChildSpansAreFilteredOnlyInsideHealthRequests));
        var capture = new ActivityCapture();
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name)
            .AddProcessor(new HealthCheckActivityProcessor()).AddProcessor(capture).Build();
        using (var request = source.StartActivity("request", ActivityKind.Server)!)
        {
            request.SetCustomProperty(HealthCheckActivityProcessor.RequestProperty, health);
            request.SetTag("http.response.status_code", 503);
            using var dependency = source.StartActivity("dependency", ActivityKind.Client);
        }
        Assert.Equal(new[] { exported, true }, capture.Decisions);
    }

    [Theory]
    [InlineData("GET", "/api/health", LogLevel.Information, false)]
    [InlineData("GET", "/API/HEALTH/", LogLevel.Warning, false)]
    [InlineData("GET", "/api/health", LogLevel.Error, true)]
    [InlineData("GET", "/api/health", LogLevel.Critical, true)]
    [InlineData("POST", "/api/health", LogLevel.Information, true)]
    [InlineData("GET", "/api/health/other", LogLevel.Information, true)]
    [InlineData("GET", "/api/activities", LogLevel.Information, true)]
    public void LogsFilterOnlyRoutineHealthMessages(string method, string path, LogLevel level, bool recorded)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        var capture = new LogCapture();
        using var factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options => options
            .AddProcessor(new HealthCheckLogProcessor(new HttpContextAccessor { HttpContext = context }))
            .AddProcessor(capture)));
        using var activity = new Activity("request").Start();
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        factory.CreateLogger("test").Log(level, "Request log");
        Assert.Equal(recorded, Assert.Single(capture.Decisions));
    }

    [Fact]
    public void StartingLogsAreFilteredBeforeRequestEnrichmentAndExceptionsAreRetained()
    {
        var capture = new LogCapture();
        using var factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options => options
            .AddProcessor(new HealthCheckLogProcessor(new HttpContextAccessor()))
            .AddProcessor(capture)));
        using var activity = new Activity("request").Start();
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        var logger = factory.CreateLogger("test");
        logger.LogInformation("Request starting {Method} {Path}", "GET", "/api/health");
        logger.LogInformation(new InvalidOperationException("Failure"), "Request starting {Method} {Path}", "GET", "/api/health");
        logger.LogInformation("Request starting {Method} {Path}", "GET", "/api/activities");
        Assert.Equal(new[] { false, true, true }, capture.Decisions);
    }

    [Fact]
    public void BatchExporterOmitsSuccessfulHealthRequestsAndTheirChildSpans()
    {
        using var source = new ActivitySource(nameof(BatchExporterOmitsSuccessfulHealthRequestsAndTheirChildSpans));
        var exporter = new ActivityExporter();
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name)
            .AddProcessor(new HealthCheckActivityProcessor())
            .AddProcessor(new BatchActivityExportProcessor(exporter)).Build();
        foreach (var (health, status) in new[] { (true, 200), (true, 503), (false, 200) })
        {
            using var request = source.StartActivity($"request-{health}-{status}", ActivityKind.Server)!;
            request.SetCustomProperty(HealthCheckActivityProcessor.RequestProperty, health);
            request.SetTag("http.response.status_code", status);
            using var child = source.StartActivity("dependency", ActivityKind.Client);
        }
        Assert.True(provider.ForceFlush());
        Assert.Equal(new[] { "request-True-503", "dependency", "request-False-200" }, exporter.Names);
    }

    [Fact]
    public void LogsAfterHttpContextCleanupStillRecognizeTheHealthActivity()
    {
        using var source = new ActivitySource(nameof(LogsAfterHttpContextCleanupStillRecognizeTheHealthActivity));
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).Build();
        var capture = new LogCapture();
        using var factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options => options
            .AddProcessor(new HealthCheckLogProcessor(new HttpContextAccessor()))
            .AddProcessor(capture)));
        using var request = source.StartActivity("request", ActivityKind.Server)!;
        request.SetCustomProperty(HealthCheckActivityProcessor.RequestProperty, true);
        factory.CreateLogger("test").LogInformation("Request finished");
        Assert.False(Assert.Single(capture.Decisions));
    }

    private sealed class ActivityExporter : BaseExporter<Activity>
    {
        public List<string> Names { get; } = [];
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                Names.Add(activity.DisplayName);
            }
            return ExportResult.Success;
        }
    }

    [Fact]
    public async Task RegisteredApplicationInsightsPipelineOmitsHealthyTelemetryAndExportsFailuresAndOtherRequests()
    {
        using var storage = new SqliteFixture();
        using var transport = new RecordingTransport();
        using var httpClient = new HttpClient(transport);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(Extensions).Assembly.GetName().Name
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "InstrumentationKey=11111111-1111-1111-1111-111111111111;IngestionEndpoint=https://example.invalid/",
            ["ConnectionStrings:HomeMaintenance"] = storage.ConnectionString,
            ["ApplicationInsights:SamplingRatio"] = "1",
            ["ApplicationInsights:EnableQuickPulseMetricStream"] = "false"
        });
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);
        builder.Services.Configure<AzureMonitorExporterOptions>(options =>
        {
            options.Transport = new HttpClientTransport(httpClient);
            options.DisableOfflineStorage = true;
        });
        await using var app = builder.Build();
        app.UseHomeMaintenance();
        await app.StartAsync();
        var tracer = app.Services.GetRequiredService<TracerProvider>();
        var logs = app.Services.GetRequiredService<LoggerProvider>();
        using var client = app.GetTestClient();
        using var healthy = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
        Assert.True(tracer.ForceFlush());
        Assert.True(logs.ForceFlush());
        Assert.DoesNotContain("/api/health", string.Join("\n", transport.Payloads));
        transport.Payloads.Clear();
        await using var connection = await storage.OpenAsync();
        using var drop = connection.CreateCommand();
        drop.CommandText = "DROP TABLE MaintenanceEntries; DROP TABLE Activities;";
        await drop.ExecuteNonQueryAsync();
        using var failed = await client.GetAsync("/api/health");
        await ApiContractTests.AssertErrorAsync(failed, 503, "SERVICE_UNAVAILABLE");
        using var unrelated = await client.GetAsync("/api/activities");
        await ApiContractTests.AssertErrorAsync(unrelated, 401, "UNAUTHORIZED");
        Assert.True(tracer.ForceFlush());
        Assert.True(logs.ForceFlush());
        var payload = string.Join("\n", transport.Payloads);
        Assert.Contains("/api/health", payload);
        Assert.Contains("503", payload);
        Assert.Contains("ExceptionData", payload);
        Assert.Contains("/api/activities", payload);
    }

    private sealed class RecordingTransport : HttpMessageHandler
    {
        public ConcurrentQueue<string> Payloads { get; } = new();

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            SendAsync(request, cancellationToken).GetAwaiter().GetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
            {
                var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                if (request.Content.Headers.ContentEncoding.Contains("gzip"))
                {
                    using var input = new MemoryStream(bytes);
                    using var gzip = new GZipStream(input, CompressionMode.Decompress);
                    using var reader = new StreamReader(gzip);
                    Payloads.Enqueue(await reader.ReadToEndAsync(cancellationToken));
                }
                else
                {
                    Payloads.Enqueue(Encoding.UTF8.GetString(bytes));
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"itemsReceived\":1,\"itemsAccepted\":1,\"errors\":[]}")
            };
        }
    }

    private sealed class ActivityCapture : BaseProcessor<Activity>
    {
        public List<bool> Decisions { get; } = [];
        public override void OnEnd(Activity activity) => Decisions.Add(activity.IsAllDataRequested);
    }

    private sealed class LogCapture : BaseProcessor<LogRecord>
    {
        public List<bool> Decisions { get; } = [];
        public override void OnEnd(LogRecord record) => Decisions.Add(record.TraceFlags.HasFlag(ActivityTraceFlags.Recorded));
    }
}