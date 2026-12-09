using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Dibix.Http.Client
{
    /// <summary>
    /// Write the W3C baggage header from <see cref="Activity.Current"/> (https://www.w3.org/TR/baggage/).
    /// On .NET (Core), HttpClient already propagates the current activity, so this handler is only registered by AddBuiltinHttpMessageHandlers on .NET Framework.
    /// </summary>
    public sealed class BaggagePropagationHttpMessageHandler : DelegatingHandler
    {
        #region Fields
        private const string HeaderName = "baggage";
        #endregion

        #region Overrides
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            AddBaggageHeader(request);
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        #endregion

        #region Private Methods
        private static void AddBaggageHeader(HttpRequestMessage request)
        {
            if (request.Headers.Contains(HeaderName))
                return;

            ICollection<string> items = Activity.Current?.Baggage.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value ?? "")}").ToArray() ?? [];
            if (items.Count == 0)
                return;

            request.Headers.TryAddWithoutValidation(HeaderName, String.Join(",", items));
        }
        #endregion
    }
}