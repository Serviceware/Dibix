using System.Diagnostics;

namespace Dibix.Hosting.Abstractions.Diagnostics
{
    internal static class DatabaseAccessorDiagnostics
    {
        public const string ActivitySourceName = "Dibix";
        private static readonly ActivitySource ActivitySource = new ActivitySource(ActivitySourceName);

        // Covers the whole lifetime of a database accessor. Commands executed through it are traced by the SqlClient instrumentation as child spans.
        public static Activity? StartActivity() => ActivitySource.StartActivity("DatabaseAccessor");
    }
}