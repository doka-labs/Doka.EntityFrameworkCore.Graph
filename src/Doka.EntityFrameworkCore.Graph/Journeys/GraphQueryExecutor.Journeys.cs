namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphQueryExecutor
{
    internal GraphSupport QualifyJourney<TGraphKey, TNodeKey, TEdgeKey>(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var common = GraphQueryQualification.Inspect(request.Read, temporalJourney: true);
        var edges = request.Read.Binding.Descriptor.Sources.Where(source => source.Kind is GraphSourceKind.Edge);
        var selected = edges.Any(source => source.Roles.Any(role =>
            role.Kind is GraphRoleKind.DurationConstant or GraphRoleKind.DurationRead
            && StringComparer.Ordinal.Equals(role.Name, request.DurationName)));

        if (!selected)
        {
            common = GraphQueryQualification.Combine(
                common,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedDurationRoleRequired")]));
        }

        return GraphQueryQualification.Combine(common, QualifyJourneyCore(request));
    }

    internal Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>> JourneyAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        GraphQueryQualification.EnsureExecutable(QualifyJourney(request));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Journey,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.JourneyCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>>
        ExploreJourneyAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        GraphQueryQualification.EnsureExecutable(QualifyJourney(request));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Journey,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExploreJourneyCoreAsync(state.Request, operationCancellationToken),
            static result => result.StopReason,
            cancellationToken);
    }

    protected virtual GraphSupport QualifyJourneyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("NativeJourneyExecutorRequired")]);

    protected virtual Task<GraphJourneyResult<TGraphKey, TNodeKey, TEdgeKey>>
        JourneyCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This provider has no native journey executor.");

    protected virtual Task<GraphJourneyExploration<TGraphKey, TNodeKey, TEdgeKey>>
        ExploreJourneyCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This provider has no native journey executor.");
}
