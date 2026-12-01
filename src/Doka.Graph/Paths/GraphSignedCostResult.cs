namespace Doka.Graph;

/// <summary>Reports a signed optimum, no route, or the proved absence of a finite minimum.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected native long or decimal cost type.</typeparam>
[PublicAPI]
public sealed class GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Creates one consistent proved signed outcome without inventing a finite cycle cost.</summary>
    internal GraphSignedCostResult(
        GraphSignedCostOutcome outcome,
        GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>? path
    )
    {
        if (outcome is not (GraphSignedCostOutcome.Found
            or GraphSignedCostOutcome.NoRoute
            or GraphSignedCostOutcome.NoFiniteMinimum))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }

        if (outcome is GraphSignedCostOutcome.Found != path is not null)
        {
            throw new ArgumentException("Only a found signed result owns a finite path.", nameof(path));
        }

        Outcome = outcome;
        Path = path;
    }

    /// <summary>Gets the proved outcome, including a relevant negative-cycle result.</summary>
    public GraphSignedCostOutcome Outcome { get; }

    /// <summary>Gets the stable finite winner only for Found.</summary>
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
