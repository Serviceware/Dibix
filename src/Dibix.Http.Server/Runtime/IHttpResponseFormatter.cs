using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dibix.Http.Server
{
    public abstract class HttpResponseFormatter<TRequest> where TRequest : IHttpRequestDescriptor
    {
        // Responses may be stored in a private cache, even if the request carried credentials.
        // Without this, a token swap could replay the cached representation of another principal.
        protected const string AuthorizationVary = "Authorization";
        protected static readonly TimeSpan FileCacheMaxAge = TimeSpan.FromDays(365d); // 1 year

        public abstract Task<object> Format(object result, TRequest request, HttpActionDefinition action, CancellationToken cancellationToken);

        protected static string GetContentDispositionType(ContentDispositionType dispositionType) => dispositionType switch
        {
            ContentDispositionType.Inline => "inline",
            ContentDispositionType.Attachment => "attachment",
            _ => throw new ArgumentOutOfRangeException(nameof(dispositionType), dispositionType, null)
        };

        // RFC 9111 section 3.5: 'public' lets a shared cache (proxy, CDN) store a response to a request that carried credentials and serve it to other requesters.
        // Therefore only responses of actions, that can only be accessed anonymously, are marked as 'public'; anything else is restricted to the private cache of the user.
        protected static bool IsPublicCacheable(HttpActionDefinition action) => action.SecuritySchemes.All(x => x == SecuritySchemeNames.Anonymous);

        // Returns the formatted entity tag for a result, whose contract is marked with '$containsEtag', or for a statement that reports 'Not Modified' via its '/* @NotModified */' output parameter
        protected static string GetEntityTag(object result) => result is IETagProvider etagProvider ? $"\"{etagProvider.ETag}\"" : null;
    }
}