using System.Diagnostics;
using OpenTelemetry;

namespace Eklee.HomeMaintenance.Telemetry;

public sealed class HealthCheckActivityProcessor : BaseProcessor<Activity>
{
    public const string RequestProperty = "Eklee.HomeMaintenance.HealthCheck";

    public override void OnEnd(Activity activity)
    {
        if (activity.Kind == ActivityKind.Server)
        {
            if (activity.GetCustomProperty(RequestProperty) is true &&
                activity.GetTagItem("http.response.status_code") is 200 && activity.Status != ActivityStatusCode.Error)
            {
                activity.IsAllDataRequested = false;
                activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            }
        }
        else if (activity.Status != ActivityStatusCode.Error && IsHealthCheckActivity(activity))
        {
            activity.IsAllDataRequested = false;
            activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        }
    }

    public static bool IsHealthCheckActivity(Activity? activity)
    {
        for (var current = activity; current is not null; current = current.Parent)
        {
            if (current.Kind == ActivityKind.Server)
            {
                return current.GetCustomProperty(RequestProperty) is true;
            }
        }
        return false;
    }
}