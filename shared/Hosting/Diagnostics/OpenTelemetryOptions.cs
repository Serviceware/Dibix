using System;
using System.Collections.Generic;
using OpenTelemetry.Exporter;

namespace Dibix.Hosting.Abstractions.Diagnostics
{
    internal sealed class OpenTelemetryOptions
    {
        public const string ConfigurationSectionName = "OpenTelemetry";

        public string? EndpointUrl { get; set; }
        public string? ServiceName { get; set; }
        public string Protocol { get; set; } = "grpc";

        // Keys of W3C baggage items that are recorded as attributes of the request span (allow-list, since baggage is controlled by the client)
        public ICollection<string> BaggageSpanAttributes { get; } = new List<string>();

        // Values of the OpenTelemetry specification (OTEL_EXPORTER_OTLP_PROTOCOL)
        public OtlpExportProtocol GetExportProtocol() => Protocol switch
        {
            "grpc" => OtlpExportProtocol.Grpc,
            "http/protobuf" => OtlpExportProtocol.HttpProtobuf,
            _ => throw new InvalidOperationException($"Unsupported OTLP export protocol '{Protocol}' configured in '{ConfigurationSectionName}:{nameof(Protocol)}'. Supported values: grpc, http/protobuf")
        };
    }
}