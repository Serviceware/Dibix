namespace Dibix.Sdk.CodeGeneration
{
    // String OUTPUT parameter marked with '/* @NotModified */'. A non-NULL value means 'Not Modified' and is the ETag of the client's representation.
    public sealed class SqlNotModifiedParameter
    {
        public string Name { get; }
        public SourceLocation Location { get; }

        public SqlNotModifiedParameter(string name, SourceLocation location)
        {
            Name = name;
            Location = location;
        }
    }
}