namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports one machine-readable prerequisite without performing an execution probe.</summary>
[PublicAPI]
public sealed class GraphSupportRequirement
{
    internal GraphSupportRequirement(
        string code
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    /// <summary>Gets the stable requirement code; consumers need not parse diagnostic messages.</summary>
    public string Code { get; }
}
