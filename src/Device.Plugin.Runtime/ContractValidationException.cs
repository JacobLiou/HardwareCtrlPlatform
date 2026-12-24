namespace Device.Plugin.Runtime;

public sealed class ContractValidationException : Exception
{
    public ContractValidationException(IEnumerable<string> errors)
        : base(BuildMessage(errors, out var distinct))
    {
        Errors = distinct;
    }

    public IReadOnlyList<string> Errors { get; }

    private static string BuildMessage(IEnumerable<string> errors, out IReadOnlyList<string> distinct)
    {
        ArgumentNullException.ThrowIfNull(errors);
        distinct = errors
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (distinct.Count == 0)
        {
            distinct = ["Unknown contract validation error."];
        }

        return $"Contract validation failed ({distinct.Count} error(s)):{Environment.NewLine}- " +
            string.Join($"{Environment.NewLine}- ", distinct);
    }
}
