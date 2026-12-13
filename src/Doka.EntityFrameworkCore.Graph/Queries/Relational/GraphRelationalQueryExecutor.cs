namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares terminal dispatch and source ownership while providers retain native qualification and IO.</summary>
/// <remarks>
/// Source factories describe lazy operation owners. Creating a structural source must not initialize
/// cost, availability or journey readers. Native equality, isolation and transport remain source responsibilities.
/// </remarks>
internal abstract partial class GraphRelationalQueryExecutor : GraphQueryExecutor
{
    private static readonly GraphQueryOptions s_staticPair = new()
    {
        Algorithms = new GraphAlgorithmOptions { BidirectionalPairs = true },
    };

    // WHY: A static pair can expand the smaller frontier. Preserve the reference traversal order for
    // budget boundaries, explicit comparisons and requests with time or user-defined admission rules.
    private static GraphQueryOptions PairOptions<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var options = request.Binding.Options;

        return options is
                { Algorithms: null, MaxElapsedTime: null, MaxExaminedTransitions: null, MaxRetainedSearchStates: null }
            && request.IsUnfilteredStatic
                ? s_staticPair
                : options;
    }

    /// <summary>Creates the lazy structural source without opening or reading its native connection.</summary>
    protected abstract IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateSource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Creates only the explicitly selected cost source in the request's native read view.</summary>
    protected abstract IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
        CreateCostSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(
            GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct;

    /// <summary>Creates only the explicitly selected journey source in the request's native read view.</summary>
    protected abstract IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateJourneySource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <inheritdoc />
    protected override Task<bool> ContainsNodeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(CreateSource(request), request, ContainsAsync, cancellationToken);

    /// <inheritdoc />
    protected override Task<bool> ReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        CreateSource(request),
        request,
        static (source, operation, callbackCancellationToken) =>
            new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                .CanReachAsync(
                    operation.Source,
                    operation.Target,
                    operation.Direction,
                    PairOptions(operation),
                    callbackCancellationToken),
        cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphReachabilityExploration>
        ExploreReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunAsync(
        CreateSource(request),
        request,
        static (source, operation, callbackCancellationToken) =>
            new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                .ExploreReachabilityAsync(
                    operation.Source,
                    operation.Target,
                    operation.Direction,
                    operation.Binding.Options,
                    callbackCancellationToken),
        cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphPathResult<TGraphKey, TNodeKey, TEdgeKey>>
        FindPathCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunAsync(
        CreateSource(request),
        request,
        static (source, operation, callbackCancellationToken) =>
            operation.Operation is GraphStructuralOperation.ShortestPath
                ? new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                    .ShortestPathAsync(
                        operation.Source,
                        operation.Target,
                        operation.Direction,
                        PairOptions(operation),
                        callbackCancellationToken)
                : new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                    .FindPathAsync(
                        operation.Source,
                        operation.Target,
                        operation.Direction,
                        operation.Binding.Options,
                        callbackCancellationToken),
        cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphPathExploration<TGraphKey, TNodeKey, TEdgeKey>>
        ExplorePathCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunAsync(
        CreateSource(request),
        request,
        static (source, operation, callbackCancellationToken) =>
            operation.Operation is GraphStructuralOperation.ShortestPath
                ? new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                    .ExploreShortestPathAsync(
                        operation.Source,
                        operation.Target,
                        operation.Direction,
                        operation.Binding.Options,
                        callbackCancellationToken)
                : new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                    .ExploreFindPathAsync(
                        operation.Source,
                        operation.Target,
                        operation.Direction,
                        operation.Binding.Options,
                        callbackCancellationToken),
        cancellationToken);

    /// <summary>Answers membership without requiring traversal admission or activating feature readers.</summary>
    private static async ValueTask<bool> ContainsAsync<TGraphKey, TNodeKey, TEdgeKey>(
        IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var execution = new GraphExecutionScope(request.Binding.Options, cancellationToken);
        execution.Checkpoint(cancellationToken);
        var inspection = await source
            .InspectNodeAsync(request.Source, execution, cancellationToken)
            .ConfigureAwait(false);

        execution.Checkpoint(cancellationToken);

        return inspection is { Exists: true, IsAdmitted: true };
    }

    /// <summary>Closes native ownership after Core cleanup while preserving original failure identities.</summary>
    protected static async Task<TResult> RunAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        Func<IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>,
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>, CancellationToken, ValueTask<TResult>> operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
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

        // WHY: Disposing a native source before the solver releases its cursors would invalidate
        // live readers. A cleanup fault also must not replace a native, cancellation or budget fault.
        failure = await GraphReadCleanup
            .CaptureAsync(source, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }
}
