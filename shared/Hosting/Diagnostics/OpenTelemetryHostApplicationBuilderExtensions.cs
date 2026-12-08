using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Dibix.Hosting.Abstractions.Diagnostics
{
    internal static class OpenTelemetryHostApplicationBuilderExtensions
    {
        // OpenTelemetry is optional and only registered, if an OTLP endpoint is configured
        public static void AddOpenTelemetry(this IHostApplicationBuilder builder, string defaultServiceName, Action<TracerProviderBuilder, OpenTelemetryOptions> configureTracing, Action<MeterProviderBuilder> configureMetrics)
        {
            OpenTelemetryOptions options = builder.Configuration.GetSection(OpenTelemetryOptions.ConfigurationSectionName).Bind<OpenTelemetryOptions>();
            if (String.IsNullOrEmpty(options.EndpointUrl))
                return;

            string serviceName = String.IsNullOrEmpty(options.ServiceName) ? defaultServiceName : options.ServiceName;

            builder.Services
                   .AddOpenTelemetry()
                   .ConfigureResource(x => x.AddService(serviceName))
                   .WithTracing(x =>
                   {
                       x.AddSource(DatabaseAccessorDiagnostics.ActivitySourceName)
                        .AddHttpClientInstrumentation()
                        .AddSqlClientInstrumentation();
                       configureTracing(x, options);
                   })
                   .WithMetrics(x =>
                   {
                       x.AddHttpClientInstrumentation()
                        .AddRuntimeInstrumentation()
                        .AddProcessInstrumentation();
                       configureMetrics(x);
                   })
                   .WithLogging()
                   .UseOtlpExporter(options.GetExportProtocol(), new Uri(options.EndpointUrl));
        }
    }
}