namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Connects the typed mutation facade to the actual native writer and maintenance owners.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphMutationExecutor : GraphMutationExecutor, IGraphAdjacencyMaintenanceExecutor
{
    /// <inheritdoc />
    internal override string ProviderName => MySqlGraphOperationQualification.ProviderName;

    /// <inheritdoc />
    public GraphSupport InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        operation);

    /// <inheritdoc />
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        options,
        cancellationToken);

    /// <inheritdoc />
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        mode,
        cancellationToken);

    /// <inheritdoc />
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        cancellationToken);

    /// <inheritdoc />
    internal override bool HasMappedChangeJournal(
        IModel model,
        string identity
    ) => model.FindAnnotation(MySqlGraphJournalDefinition.OwnerAnnotation)
            ?.Value is string owner
        && owner == identity
        && model.FindAnnotation(MySqlGraphJournalDefinition.AnnotationName)
            ?.Value is string;

    /// <inheritdoc />
    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    ) => MySqlGraphEdgeWriter.Inspect(binding);

    /// <inheritdoc />
    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.EnsureAsync(request, cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.EnsureAsync(request, cancellationToken);

    /// <inheritdoc />
    protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => MySqlGraphEdgeWriter.RemoveAsync(request, cancellationToken);
}
