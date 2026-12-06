using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;

namespace Eklee.HomeMaintenance.Telemetry;

[ProviderAlias("OpenTelemetry")]
public sealed class HealthCheckLoggerProvider(OpenTelemetryLoggerProvider inner, IHttpContextAccessor accessor)
    : ILoggerProvider, ISupportExternalScope
{
    public ILogger CreateLogger(string categoryName) => new HealthCheckLogger(inner.CreateLogger(categoryName), accessor);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) =>
        ((ISupportExternalScope)inner).SetScopeProvider(scopeProvider);

    public void Dispose() => inner.Dispose();

    private sealed class HealthCheckLogger(ILogger inner, IHttpContextAccessor accessor) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Error && exception is null && IsHealthCheck(state))
            {
                return;
            }
            inner.Log(logLevel, eventId, state, exception, formatter);
        }

        private bool IsHealthCheck<TState>(TState state)
        {
            if (accessor.HttpContext?.Request.IsHealthCheck() == true ||
                HealthCheckActivityProcessor.IsHealthCheckActivity(Activity.Current))
            {
                return true;
            }

            if (state is not IEnumerable<KeyValuePair<string, object?>> attributes)
            {
                return false;
            }

            string? method = null;
            string? path = null;
            foreach (var attribute in attributes)
            {
                if (attribute.Key == "Method")
                {
                    method = attribute.Value as string;
                }
                else if (attribute.Key == "Path")
                {
                    path = attribute.Value as string;
                }
            }
            return HttpMethods.IsGet(method ?? "") && Extensions.IsHealthCheckPath(path);
        }
    }
}