namespace Station.Flow;

public sealed class FlowCompileException : Exception
{
    public FlowCompileException(IEnumerable<string> errors)
        : base("Flow compilation failed: " + string.Join("; ", errors))
    {
        Errors = errors.ToArray();
    }

    public IReadOnlyList<string> Errors { get; }
}
