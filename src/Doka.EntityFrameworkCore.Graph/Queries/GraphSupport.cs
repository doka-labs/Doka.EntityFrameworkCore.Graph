namespace Doka.EntityFrameworkCore.Graph;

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
