namespace Dibix
{
    public interface IETagResult
    {
        bool IsNotModified { get; }
        string ETag { get; }
        object Value { get; }
    }
}