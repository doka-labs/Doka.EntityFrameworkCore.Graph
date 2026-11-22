namespace Doka.Graph;

/// <summary>Holds the immutable structural rules shared by graph validation and mutation planning.</summary>
/// <remarks>
/// Instances can be shared concurrently. Multigraph mode changes edge identity, not endpoint
/// validation. Reflexive reachability does not depend on allowing stored self-loops.
/// </remarks>
[PublicAPI]
public sealed class GraphRules
{
    /// <summary>Creates explicitly directed, undirected, or mixed graph rules.</summary>
    /// <param name="kind">The structural kind fixed by the graph definition.</param>
    /// <param name="allowSelfLoops">Whether an explicitly stored edge may connect a node to itself.</param>
    /// <param name="isMultigraph">Whether parallel edges have independent mapped identities.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind" /> is unknown.</exception>
    public GraphRules(
        GraphKind kind,
        bool allowSelfLoops = false,
        bool isMultigraph = false
    )
    {
        if (kind is not (GraphKind.Directed or GraphKind.Undirected or GraphKind.Mixed))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        AllowSelfLoops = allowSelfLoops;
        IsMultigraph = isMultigraph;
    }

    /// <summary>Gets the graph's explicitly selected structural kind.</summary>
    public GraphKind Kind { get; }

    /// <summary>Gets whether explicitly stored self-loops are permitted.</summary>
    public bool AllowSelfLoops { get; }

    /// <summary>Gets whether parallel edges have independent mapped identities.</summary>
    public bool IsMultigraph { get; }

    /// <summary>Checks an edge's direction and self-loop rule without reading or changing graph state.</summary>
    /// <typeparam name="TNodeKey">The complete node-key type in the bound graph definition.</typeparam>
    /// <param name="source">The complete source key, including any resource-kind component.</param>
    /// <param name="target">The complete target key.</param>
    /// <param name="kind">The edge's structural kind.</param>
    /// <param name="comparer">
    /// The mapping-qualified node equality. Omission uses CLR value equality and makes no claim
    /// about database collations; a persistence adapter must supply its qualified comparison.
    /// </param>
    /// <exception cref="ArgumentNullException">An endpoint is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind" /> is unknown.</exception>
    /// <exception cref="GraphException">The edge kind or self-loop violates this definition.</exception>
    public void ValidateEdge<TNodeKey>(
        TNodeKey source,
        TNodeKey target,
        EdgeKind kind,
        IEqualityComparer<TNodeKey>? comparer = null
    )
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        ValidateEdgeKind(kind);

        // WHY: Allowed self-loops must not evaluate a supplied comparer, even if it would throw.
        if (!AllowSelfLoops)
        {
            ValidateSelfLoop((comparer ?? EqualityComparer<TNodeKey>.Default).Equals(source, target));
        }
    }

    /// <summary>Checks structural rules using the persistence adapter's qualified endpoint-equality fact.</summary>
    /// <remarks>This overload neither infers equality nor replaces traversal admission and accounting.</remarks>
    internal void ValidateEdge(
        EdgeKind kind,
        bool isSelf
    )
    {
        ValidateEdgeKind(kind);
        ValidateSelfLoop(isSelf);
    }

    /// <summary>Rejects undefined kinds before checking graph-specific compatibility.</summary>
    private void ValidateEdgeKind(
        EdgeKind kind
    )
    {
        EdgeKindRules.Validate(kind, nameof(kind));

        var permittedKind = Kind switch
        {
            GraphKind.Directed => kind is EdgeKind.Directed,
            GraphKind.Undirected => kind is EdgeKind.Undirected,
            GraphKind.Mixed => true,
            _ => false,
        };

        if (!permittedKind)
        {
            throw new GraphException(
                GraphErrorCode.InvalidData,
                "The edge kind is not permitted by the graph definition.");
        }
    }

    /// <summary>Applies the same self-loop policy to caller-computed and adapter-qualified equality.</summary>
    private void ValidateSelfLoop(
        bool isSelf
    )
    {
        if (!AllowSelfLoops
            && isSelf)
        {
            throw new GraphException(
                GraphErrorCode.InvalidData,
                "The graph definition does not permit stored self-loops.");
        }
    }
}
