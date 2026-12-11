namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Executes structural terminals through the existing traversal and operation-owned native source.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphQueryExecutor : GraphRelationalQueryExecutor
{
    /// <inheritdoc />
    public override string ProviderName => MySqlGraphOperationQualification.ProviderName;

    /// <inheritdoc />
    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => MySqlGraphOperationQualification.Inspect(request);

    /// <inheritdoc />
    protected override IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateSource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
        ) => new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);

    /// <inheritdoc />
    protected override async Task<bool> ReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
    {
        if (request.Binding.Options.Algorithms is { BidirectionalPairs: true } or { PrefetchSourceCount: > 0 })
        {
            return await base
                .ReachabilityCoreAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        var result = await RunReachabilityAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return result.IsReachable
            ?? throw new InvalidOperationException("An exact graph terminal returned no proof.");
    }

    /// <inheritdoc />
    protected override Task<GraphReachabilityExploration>
        ExploreReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => RunReachabilityAsync(request, cancellationToken);

    /// <summary>Runs the core direct reference through the same source qualification and final cleanup.</summary>
    internal Task<bool> ReferenceReachabilityAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        GraphQueryQualification.EnsureExecutable(Qualify(request));

        if (request.Operation is not GraphStructuralOperation.Reachability
            || request.Exploratory)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The direct reference requires an exact reachability request.");
        }

        return RunAsync(
            CreateSource(request),
            request,
            static (source, operation, callbackCancellationToken) =>
                new GraphTraversal<TGraphKey, TNodeKey, TEdgeKey>(source)
                    .CanReachAsync(
                        operation.Source,
                        operation.Target,
                        operation.Direction,
                        operation.Binding.Options,
                        callbackCancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Selects the single recursive native query unless an explicit traversal algorithm is requested.
    /// </summary>
    private static MySqlGraphRecursiveShape? RecursivePlan<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => request.Binding.Options.Algorithms?.DiscoveryRoundWorkset is not true
        && request.Binding.Options.Algorithms?.BidirectionalPairs is not true
        && request.Binding.Options.Algorithms?.PrefetchSourceCount is not > 0
            ? MySqlGraphOperationQualification.SelectRecursive(request)
            : null;

    private static async Task<GraphReachabilityExploration> RunReachabilityAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        var execution = new GraphExecutionScope(
            request.Binding.Options,
            observations: request.Binding.Options.Algorithms?.StructuralObservations,
            timeProvider: null,
            cancellationToken: cancellationToken);

        GraphReachabilityExploration? result = null;
        Exception? failure = null;

        try
        {
            if (RecursivePlan(request) is { } recursive)
            {
                result = await MySqlGraphRecursiveQuery
                    .ExecuteAsync(
                        request,
                        source,
                        recursive,
                        execution,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                MySqlGraphSession? session = null;

                // WHY: Returns the ValueTask of the workset CreateAsync unchanged for the createWorkset contract of
                // GraphRelationalReachability.RunAsync.
                ValueTask<GraphWorkset<TNodeKey>> Create(
                    CancellationToken operationCancellationToken
                )
                {
                    session = source.GetInitializedSession(execution, operationCancellationToken);

                    return request.Binding.Descriptor.Workset.IsInstalled
                        ? MySqlGraphInstalledWorkset<TNodeKey>.CreateAsync(
                            session,
                            request.Binding.GraphInstance,
                            operationCancellationToken,
                            request.Binding.Options.Algorithms?.DiscoveryRoundWorkset ?? false)
                        : MySqlGraphTemporaryWorkset<TNodeKey>.CreateAsync(
                            session,
                            request.Binding.GraphInstance,
                            operationCancellationToken,
                            request.Binding.Options.Algorithms?.DiscoveryRoundWorkset ?? false);
                }

                IGraphEdgeCursor<TNodeKey, TEdgeKey> Open(
                    GraphWorkset<TNodeKey> workset,
                    GraphWorksetPortion<TNodeKey> portion
                ) => MySqlGraphWorksetQuery.OpenEdges(
                    request,
                    source,
                    session
                    ?? throw new InvalidOperationException("A frontier requires its initialized native session."),
                    workset,
                    portion,
                    request.Direction);

                result = await GraphRelationalReachability
                    .RunAsync(
                        request,
                        source,
                        execution,
                        Create,
                        Open,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var primaryFailure = failure;
        failure = await GraphReadCleanup
            .CaptureAsync(source, failure)
            .ConfigureAwait(false);

        if (failure is GraphBudgetExceededException budget
            && execution.IsEligibleBudgetStop(budget)
            && request.Exploratory
            && ReferenceEquals(failure, primaryFailure))
        {
            return new GraphReachabilityExploration(null, budget.StopReason);
        }

        GraphReadCleanup.Throw(failure);

        return result ?? throw new InvalidOperationException("A reachability terminal produced no result.");
    }
}
