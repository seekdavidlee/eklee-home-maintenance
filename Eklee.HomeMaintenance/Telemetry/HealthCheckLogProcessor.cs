using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Eklee.HomeMaintenance.Telemetry;

public sealed class HealthCheckLogProcessor(IHttpContextAccessor accessor) : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord record)
    {
        if (record.LogLevel >= LogLevel.Error || record.Exception is not null)
        {
            return;
        }

        var isHealthCheck = accessor.HttpContext?.Request.IsHealthCheck() == true ||
            HealthCheckActivityProcessor.IsHealthCheckActivity(Activity.Current);
        if (!isHealthCheck && record.Attributes is not null)
        {
            string? method = null;
            string? path = null;
            foreach (var attribute in record.Attributes)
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
            isHealthCheck = HttpMethods.IsGet(method ?? "") && Extensions.IsHealthCheckPath(path);
        }

        if (isHealthCheck)
        {
            record.TraceFlags &= ~ActivityTraceFlags.Recorded;
        }
    }
}