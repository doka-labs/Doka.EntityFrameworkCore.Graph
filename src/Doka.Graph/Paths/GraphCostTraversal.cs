namespace Doka.Graph;

/// <summary>Creates the two concrete native arithmetic bindings without exposing an open numeric plugin.</summary>
internal static class GraphCostTraversal
{
    /// <summary>Binds native long weights to the exact integer reference.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, long, ExactInteger, GraphLongCostArithmetic>
        ForLong<TGraphKey, TNodeKey, TEdgeKey>(
            IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, long> source,
            GraphQueryOptions? defaults = null,
            GraphQueryOptions? hardLimits = null,
            TimeProvider? timeProvider = null,
            GraphCostSearchStrategy strategy = GraphCostSearchStrategy.Reference,
            GraphCostDiagnostics? diagnostics = null
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds native decimal weights to the exact coefficient/scale reference.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, decimal, ExactDecimal, GraphDecimalCostArithmetic>
        ForDecimal<TGraphKey, TNodeKey, TEdgeKey>(
            IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, decimal> source,
            GraphQueryOptions? defaults = null,
            GraphQueryOptions? hardLimits = null,
            TimeProvider? timeProvider = null,
            GraphCostSearchStrategy strategy = GraphCostSearchStrategy.Reference,
            GraphCostDiagnostics? diagnostics = null
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds actual integer labels to losslessly widening compact arithmetic.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, long, CompactInteger,
        GraphCompactLongCostArithmetic> ForCompactLong<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, long> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphCostSearchStrategy strategy = GraphCostSearchStrategy.CompactArithmetic,
        GraphCostDiagnostics? diagnostics = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);

    /// <summary>Binds actual decimal labels to losslessly widening coefficient arithmetic.</summary>
    internal static GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, decimal, CompactDecimal,
        GraphCompactDecimalCostArithmetic> ForCompactDecimal<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, decimal> source,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null,
        TimeProvider? timeProvider = null,
        GraphCostSearchStrategy strategy = GraphCostSearchStrategy.CompactArithmetic,
        GraphCostDiagnostics? diagnostics = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(source, defaults, hardLimits, timeProvider, strategy, diagnostics);
}
