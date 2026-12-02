namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports the number of findings within one category.</summary>
[PublicAPI]
public sealed class GraphValidationIssueCount
{
    internal GraphValidationIssueCount(
        GraphValidationCode code,
        GraphCount count
    )
    {
        ArgumentNullException.ThrowIfNull(count);
        Code = code;
        Count = count;
    }

    /// <summary>Gets the category being counted.</summary>
    public GraphValidationCode Code { get; }

    /// <summary>Gets the count and its explicit accuracy, including omitted individual findings.</summary>
    public GraphCount Count { get; }
}
