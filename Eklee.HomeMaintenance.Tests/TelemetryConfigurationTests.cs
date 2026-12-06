using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Eklee.HomeMaintenance.Tests;

public sealed class TelemetryConfigurationTests
{
    [Theory]
    [InlineData(null, "eklee-home-maintenance")]
    [InlineData("", "eklee-home-maintenance")]
    [InlineData(" ", "eklee-home-maintenance")]
    [InlineData("custom-service", "custom-service")]
    public void ApplicationInsightsUsesConfiguredServiceName(string? configuredName, string expectedName)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
            "InstrumentationKey=00000000-0000-0000-0000-000000000001;IngestionEndpoint=http://localhost:4318";
        builder.Configuration["OTEL_SERVICE_NAME"] = configuredName;
        builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);

        using var host = builder.Build();
        var provider = host.Services.GetRequiredService<TracerProvider>();
        var serviceName = provider.GetResource().Attributes.Single(attribute => attribute.Key == "service.name");

        Assert.Equal(expectedName, serviceName.Value);
        var logger = host.Services.GetServices<ILoggerProvider>().OfType<OpenTelemetryLoggerProvider>().Single();
        var loggerServiceName = logger.GetResource().Attributes.Single(attribute => attribute.Key == "service.name");
        Assert.Equal(expectedName, loggerServiceName.Value);
    }

    [Fact]
    public void ApplicationInsightsUsesEnvironmentServiceName()
    {
        var builder = Host.CreateApplicationBuilder();
        var configuredName = builder.Configuration["OTEL_SERVICE_NAME"];
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
            "InstrumentationKey=00000000-0000-0000-0000-000000000001;IngestionEndpoint=http://localhost:4318";
        builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);

        using var host = builder.Build();
        var provider = host.Services.GetRequiredService<TracerProvider>();
        var serviceName = provider.GetResource().Attributes.Single(attribute => attribute.Key == "service.name");

        Assert.Equal(string.IsNullOrWhiteSpace(configuredName) ? "eklee-home-maintenance" : configuredName,
            serviceName.Value);
    }

    [Fact]
    public void ApplicationInsightsIsNotRegisteredWithoutConnectionString()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "";
        builder.Services.AddHomeMaintenance(builder.Configuration, builder.Environment);

        using var host = builder.Build();
        Assert.Null(host.Services.GetService<TracerProvider>());
    }
}