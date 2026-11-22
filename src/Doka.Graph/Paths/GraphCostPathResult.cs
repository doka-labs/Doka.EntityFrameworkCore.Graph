namespace Doka.Graph;

/// <summary>Carries a proved nonnegative cost optimum or a proved absence of an admissible route.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected native long or decimal cost type.</typeparam>
[PublicAPI]
public sealed class GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Creates a complete result only after all selected proof obligations have finished.</summary>
    internal GraphCostPathResult(
        GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? path
    )
    {
        Path = path;
        Outcome = path is null
            ? GraphPathOutcome.NoRoute
            : GraphPathOutcome.Found;
    }

    /// <summary>Gets the proved finite route outcome.</summary>
    public GraphPathOutcome Outcome { get; }

    /// <summary>Gets the stable exact-cost route for Found, or null for a proved NoRoute.</summary>
    public GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? Path { get; }

    /// <summary>Gets the finite winning path only when this result proved Found.</summary>
    /// <param name="path">The finite winner, or null for either non-path outcome.</param>
    /// <returns>True exactly when a finite winning path is available.</returns>
    public bool TryGetPath(
        [NotNullWhen(true)] out GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? path
    )
    {
        path = Path;

        return path is not null;
    }
}
