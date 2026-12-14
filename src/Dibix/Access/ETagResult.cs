using System;

namespace Dibix
{
    // Returned by accessors of statements with a '/* @NotModified */' output parameter.
    // Holds either the result, or the ETag of the client's representation, which is still current.
    public sealed class ETagResult<T> : IETagResult where T : IETagProvider
    {
        private readonly T _value;
        private readonly string _notModifiedETag;

        public bool IsNotModified => _notModifiedETag != null;
        public string ETag => IsNotModified ? _notModifiedETag : _value?.ETag;
        public T Value => IsNotModified ? throw new InvalidOperationException($"The result is not available, because the statement reported Not Modified (ETag: {_notModifiedETag})") : _value;
        object IETagResult.Value => Value;

        private ETagResult(T value, string notModifiedETag)
        {
            _value = notModifiedETag == null ? value : default;
            _notModifiedETag = notModifiedETag;
        }

        // A non-null ETag means 'Not Modified', which the statement reports via its '/* @NotModified */' output parameter
        public static ETagResult<T> Create(T value, string notModifiedETag) => new ETagResult<T>(value, notModifiedETag);
    }
}