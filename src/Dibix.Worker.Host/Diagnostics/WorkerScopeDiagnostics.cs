using System.Diagnostics;

namespace Dibix.Worker.Host
{
    internal static class WorkerScopeDiagnostics
    {
        public const string ActivitySourceName = "Dibix.Worker";
        private static readonly ActivitySource ActivitySource = new ActivitySource(ActivitySourceName);

        // Parent span for everything traced within a worker scope (i.e. SQL/HTTP), which would otherwise not be correlated
        public static Activity? StartActivity(string initiatorFullName)
        {
            Activity? activity = ActivitySource.StartActivity("WorkerScope");
            activity?.SetTag("dibix.worker.initiator", initiatorFullName);
            return activity;
        }
    }
}