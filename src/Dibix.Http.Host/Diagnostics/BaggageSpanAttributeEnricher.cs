using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using OpenTelemetry.Instrumentation.AspNetCore;

namespace Dibix.Http.Host
{
    // Records configured W3C baggage items as attributes of the request span.
    // OpenTelemetry does not do this by itself, and BaggageActivityProcessor (OpenTelemetry.Extensions) can't be used,
    // because it reads Baggage.Current when the span starts, which the ASP.NET Core instrumentation sets only afterwards.
    // The header is read from the request itself, so the items are recorded with or without a traceparent header.
    internal sealed class BaggageSpanAttributeEnricher
    {
        public const int MaxValueLength = 512;
        private readonly HashSet<string> _allowedKeys;

        public BaggageSpanAttributeEnricher(IEnumerable<string> allowedKeys)
        {
            _allowedKeys = new HashSet<string>(allowedKeys, StringComparer.Ordinal);
        }

        public static void Register(AspNetCoreTraceInstrumentationOptions options, ICollection<string> keys)
        {
            if (keys.Count == 0)
                return;

            options.EnrichWithHttpRequest = new BaggageSpanAttributeEnricher(keys).Enrich;
        }

        public void Enrich(Activity activity, HttpRequest request)
        {
            IEnumerable<KeyValuePair<string, string?>>? baggage = DistributedContextPropagator.Current.ExtractBaggage(request.Headers, GetHeaderValue);
            if (baggage == null)
                return;

            foreach (KeyValuePair<string, string?> item in baggage)
            {
                if (item.Value == null || !_allowedKeys.Contains(item.Key))
                    continue;

                string value = item.Value.Length > MaxValueLength ? item.Value[..MaxValueLength] : item.Value;
                activity.SetTag(item.Key, value);
            }
        }

        private static void GetHeaderValue(object? carrier, string fieldName, out string? fieldValue, out IEnumerable<string>? fieldValues)
        {
            fieldValues = null;
            fieldValue = ((IHeaderDictionary)carrier!)[fieldName];
        }
    }
}