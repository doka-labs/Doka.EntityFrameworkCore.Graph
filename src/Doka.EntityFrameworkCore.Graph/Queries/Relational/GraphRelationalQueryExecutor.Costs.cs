namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalQueryExecutor
{
    /// <inheritdoc />
    protected override GraphSupport QualifyCostCore<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
    )
    {
        var read = request.Read;
        var structural = new GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>(
            read.Binding,
            GraphStructuralOperation.ShortestPath,
            request.Source,
            request.Target,
            request.Exploratory,
            read.ExplicitStructural,
            read.NodePredicates,
            read.EdgePredicates,
            read.NodeDataPredicates,
            read.EdgeDataPredicates,
            read.Direction,
            read.AsOfUtc);

        return QualifyCore(structural);
    }

    /// <inheritdoc />
    protected override async Task<TResult> ExecuteCostCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TResult>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
    {
        var source = CreateCostSource(request);
        object? result = null;
        Exception? failure = null;

        try
        {
            var options = request.Read.Binding.Options;

            // WHY: Revisit improved labels only. Keep round order for bounded and partial searches because
            // expansion order determines the budget boundary and the observable exploratory result.
            var strategy = options.Algorithms?.CostStrategy
                ?? (request is { Signed: true, Exploratory: false }
                    && options is
                        { MaxElapsedTime: null, MaxExaminedTransitions: null, MaxRetainedSearchStates: null }
                        ? GraphCostSearchStrategy.Worklist
                        : GraphCostSearchStrategy.Reference);

            var diagnostics = options.Algorithms?.CostDiagnostics;

            // WHY: TCost is long or decimal in the branches below, checked by typeof; a request typed by a generic
            // type parameter converts to the concrete request type only through object.
            if (typeof(TCost) == typeof(long))
            {
                var typedSource = (IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, long>)source;
                var typedRequest = (GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, long>)(object)request;
                result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
                    ? await ExecuteTraversalAsync(
                            GraphCostTraversal.ForCompactLong(
                                typedSource,
                                strategy: strategy,
                                diagnostics: diagnostics),
                            typedRequest,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await ExecuteTraversalAsync(
                            GraphCostTraversal.ForLong(
                                typedSource,
                                strategy: strategy,
                                diagnostics: diagnostics),
                            typedRequest,
                            cancellationToken)
                        .ConfigureAwait(false);
            }
            else if (typeof(TCost) == typeof(decimal))
            {
                var typedSource = (IGraphCostReadSource<TGraphKey, TNodeKey, TEdgeKey, decimal>)source;
                var typedRequest = (GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, decimal>)(object)request;
                result = (strategy & GraphCostSearchStrategy.CompactArithmetic) != 0
                    ? await ExecuteTraversalAsync(
                            GraphCostTraversal.ForCompactDecimal(
                                typedSource,
                                strategy: strategy,
                                diagnostics: diagnostics),
                            typedRequest,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await ExecuteTraversalAsync(
                            GraphCostTraversal.ForDecimal(
                                typedSource,
                                strategy: strategy,
                                diagnostics: diagnostics),
                            typedRequest,
                            cancellationToken)
                        .ConfigureAwait(false);
            }
            else
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "Only exact long and decimal cost roles have a native execution route.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(source, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result is TResult typed
            ? typed
            : throw new InvalidOperationException("The exact-cost terminal returned an inconsistent result type.");
    }

    // WHY: The request's signed and exploratory flags select one of four result types at run time; the result
    // crosses as object, and the caller checks it once against its TResult.
    /// <summary>Dispatches the same public terminal independently of its exact internal representation.</summary>
    private static async Task<object> ExecuteTraversalAsync<
        TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        GraphCostTraversal<TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> traversal,
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        return (request.Signed, request.Exploratory) switch
        {
            (false, false) => await traversal
                .MinimumCostAsync(
                    request.Source,
                    request.Target,
                    request.Read.Direction,
                    request.Read.Binding.Options,
                    cancellationToken)
                .ConfigureAwait(false),
            (true, false) => await traversal
                .MinimumSignedCostAsync(
                    request.Source,
                    request.Target,
                    request.Read.Direction,
                    request.Read.Binding.Options,
                    cancellationToken)
                .ConfigureAwait(false),
            (false, true) => await traversal
                .ExploreMinimumCostAsync(
                    request.Source,
                    request.Target,
                    request.Read.Direction,
                    request.Read.Binding.Options,
                    cancellationToken)
                .ConfigureAwait(false),
            (true, true) => await traversal
                .ExploreMinimumSignedCostAsync(
                    request.Source,
                    request.Target,
                    request.Read.Direction,
                    request.Read.Binding.Options,
                    cancellationToken)
                .ConfigureAwait(false),
        };
    }
}
