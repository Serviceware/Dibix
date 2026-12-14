namespace Dibix
{
    public abstract class ParametersVisitor
    {
        public static ParametersVisitor Empty { get; } = new EmptyParameters();

        // True, if the statement has a '/* @NotModified */' output parameter
        public virtual bool HasNotModifiedParameter => false;

        // True, if the statement reported 'Not Modified' via its '/* @NotModified */' output parameter
        public virtual bool IsNotModified => false;

        public abstract void VisitInputParameters(InputParameterVisitor visitParameter);
        public abstract void VisitOutputParameters(OutputParameterVisitor visitParameter);

        private sealed class EmptyParameters : ParametersVisitor
        {
            public override void VisitInputParameters(InputParameterVisitor visitParameter) { }

            public override void VisitOutputParameters(OutputParameterVisitor visitParameter) { }
        }
    }
}