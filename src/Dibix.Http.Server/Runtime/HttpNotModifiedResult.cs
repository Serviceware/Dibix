namespace Dibix.Http.Server
{
    // Passed to the response formatter, when the statement reports 'Not Modified' via its '/* @NotModified */' output parameter
    public sealed class HttpNotModifiedResult : IETagProvider
    {
        public string ETag { get; }

        internal HttpNotModifiedResult(string etag)
        {
            ETag = etag;
        }
    }
}