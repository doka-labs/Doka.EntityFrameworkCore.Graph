namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalQueryExecutor
{
    /// <inheritdoc />
    protected override GraphSupport QualifyJourneyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => QualifyCore(
        new GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>(
            request.Read.Binding,
            GraphStructuralOperation.FindPath,
            request.Source,
            request.Target,
            request.Exploratory,
            request.Read.ExplicitStructural,
            request.Read.NodePredicates,
            request.Read.EdgePredicates,
            request.Read.NodeDataPredicates,
            request.Read.EdgeDataPredicates,
            request.Read.Direction,
            request.Read.AsOfUtc));

    /// <inheritdoc />
    protected override Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>>
        JourneyCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunJourneyAsync<TGraphKey, TNodeKey, TEdgeKey, GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>>(
        request,
        static (source, operation, callbackCancellationToken) =>
            new GraphJourneyTraversal<TGraphKey, TNodeKey, TEdgeKey>(
                source,
                reductions: operation.Read.Binding.Options.Algorithms?.JourneyReductions
                ?? GraphJourneyReduction.All,
                diagnostics: operation.Read.Binding.Options.Algorithms?.JourneyDiagnostics).ExecuteAsync(
                operation.Source,
                operation.Target,
                operation.Semantics,
                operation.Read.Direction,
                operation.Read.Binding.Options,
                callbackCancellationToken),
        cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>>
        ExploreJourneyCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunJourneyAsync<TGraphKey, TNodeKey, TEdgeKey, GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>>(
        request,
        static (source, operation, callbackCancellationToken) =>
            new GraphJourneyTraversal<TGraphKey, TNodeKey, TEdgeKey>(
                source,
                reductions: operation.Read.Binding.Options.Algorithms?.JourneyReductions
                ?? GraphJourneyReduction.All,
                diagnostics: operation.Read.Binding.Options.Algorithms?.JourneyDiagnostics).ExploreAsync(
                operation.Source,
                operation.Target,
                operation.Semantics,
                operation.Read.Direction,
                operation.Read.Binding.Options,
                callbackCancellationToken),
        cancellationToken);

    /// <summary>Closes temporal native ownership after the Core journey owner releases its state.</summary>
    private async Task<TResult> RunJourneyAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        Func<IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>,
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, ValueTask<TResult>> operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var source = CreateJourneySource(request);
        TResult result = default!;
        Exception? failure = null;

        try
        {
            result = await operation(source, request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(source, failure)
            .ConfigureAwait(false);

        if (request.Read.Binding.Options.Algorithms?.JourneyDiagnostics
            is { Observations: { } observations } diagnostics)
        {
            // WHY: Native sources own cached availability/profile rows beyond Core search cleanup.
            // Publish the final native boundary only after those actual owners have also closed.
            diagnostics.Snapshot = observations.Capture();
        }

        GraphReadCleanup.Throw(failure);

        return result;
    }
}
