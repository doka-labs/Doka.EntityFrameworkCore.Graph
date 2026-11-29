namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies qualification of the complete provider, mapping, terminal and options combination.</summary>
[PublicAPI]
public enum GraphSupportStatus
{
    /// <summary>The complete combination has no remaining reported prerequisites.</summary>
    Supported,

    /// <summary>The combination requires the reported host or native conditions at execution.</summary>
    Conditional,

    /// <summary>The complete combination cannot execute through a qualified implementation.</summary>
    Unsupported,

    /// <summary>Available metadata cannot establish qualification of this combination.</summary>
    Undetermined,
}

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

/// <summary>Reports metadata qualification without opening connections or establishing a future read view.</summary>
[PublicAPI]
public sealed class GraphSupport
{
    internal GraphSupport(
        GraphSupportStatus status,
        IReadOnlyList<GraphSupportRequirement> requirements
    )
    {
        if (status is not (GraphSupportStatus.Supported
            or GraphSupportStatus.Conditional
            or GraphSupportStatus.Unsupported
            or GraphSupportStatus.Undetermined))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        Status = status;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Requirements = Array.AsReadOnly(requirements.ToArray());
    }

    internal static GraphSupport Supported { get; } = new(GraphSupportStatus.Supported, []);

    /// <summary>Gets qualification of the complete accumulated request.</summary>
    public GraphSupportStatus Status { get; }

    /// <summary>Gets the immutable requirements that remain relevant to this combination.</summary>
    public IReadOnlyList<GraphSupportRequirement> Requirements { get; }
}
