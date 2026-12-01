namespace Dibix.Hosting.Abstractions.Diagnostics
{
    internal sealed class OpenTelemetryOptions
    {
        public const string ConfigurationSectionName = "OpenTelemetry";

        public string? EndpointUrl { get; set; }
        public string? ServiceName { get; set; }
    }
}