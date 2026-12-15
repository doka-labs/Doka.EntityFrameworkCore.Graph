namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphOnlineRebuildExecutor
{
    /// <inheritdoc />
    internal override IsolationLevel RequiredIsolation => IsolationLevel.Serializable;

    /// <inheritdoc />
    public IsolationLevel OnlineRebuildIsolation => RequiredIsolation;

    /// <inheritdoc />
    public GraphSupport InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var ordinary = InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphMaintenanceOperation.Rebuild);

        if (binding.Descriptor.Adjacency?.Declaration.OnlineRebuild is not true)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("ExplicitOnlineRebuildMappingRequired")]);
        }

        return ordinary;
    }

    /// <inheritdoc />
    public Task<GraphOnlineRebuildObservation> ExecuteOnlineRebuildPhaseAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind phase,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        binding,
        (store, currentCancellationToken) => GraphRelationalAdjacencyState.ExecuteOnlineAsync(
            store,
            operation,
            phase,
            currentCancellationToken),
        cancellationToken,
        sharedExecution: phase is GraphRebuildPhaseKind.Abort
            ? null
            : operation.Execution?.Current);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <inheritdoc />
    public async Task<GraphOnlineRebuildObservation> ObserveOnlineRebuildAsync<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphOnlineRebuildOperation? operation,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        binding.HostBinding.ValidateReferenceAddress();

        if (binding.Context.Database.CurrentTransaction is not null
            || Transaction.Current is not null)
        {
            throw new InvalidOperationException("Online commit verification requires a new current observation.");
        }

        var role = binding.Descriptor.Adjacency?.Tables.Single(item => item.Role is GraphAdjacencyTableRole.Scope)
            ?? throw GraphRelationalAdjacencyState.Invalid("Online inspection requires configured adjacency.");

        var metadata = binding.Context.Model.FindEntityType(role.EntityName)
            ?? throw GraphRelationalAdjacencyState.Invalid("The configured online ownership table is absent.");

        var source = GraphRelationalMutationPhysicalSources.Get(binding.Descriptor, metadata);
        var root = GraphRelationalSourceQuery.Root(binding.Context, metadata);
        var row = Expression.Parameter(root.ElementType, "committedOnlineOwner");
        Expression predicate = Expression.Constant(true);

        // WHY: Build one left-associated scope predicate in the existing dictionary traversal order.
        // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
        foreach (var pair in GraphRelationalAdjacencyState.Scope(binding.Descriptor, binding.GraphInstance, source))
        {
            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(row, pair.Key),
                    GraphRelationalProjection.Parameter(pair.Value, pair.Key.ClrType)));
        }

        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(predicate, row));
        string[] names =
        [
            "OnlineToken", "OnlineGeneration", "OnlinePreviousGeneration", "OnlinePhase",
            "ActiveGeneration", "TargetGeneration", "OnlineRevision",
        ];

        var properties = new IProperty[names.Length];
        var values = new Expression[names.Length];

        for (var index = 0; index < names.Length; index++)
        {
            properties[index] = GraphRelationalAdjacencyState.Property(source, names[index]);
            values[index] = Expression.Convert(
                GraphRelationalProjection.Property(row, properties[index]),
                typeof(object));
        }

        var query = GraphRelationalSourceQuery.Select<object?[]>(
            root,
            Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row));

        var execution = new GraphExecutionScope(binding.Options, cancellationToken);
        using var rows = await GraphRelationalRows<object?[]>
            .ReadAsync(query, execution, 2, cancellationToken)
            .ConfigureAwait(false);

        if (rows is null
            || rows.Count == 0)
        {
            return GraphRelationalAdjacencyState.ObserveOnline(null, operation);
        }

        if (rows.Count != 1)
        {
            throw GraphRelationalAdjacencyState.Invalid("The complete online scope has multiple physical owners.");
        }

        var observed = new Dictionary<IProperty, object?>(properties.Length);

        for (var index = 0; index < properties.Length; index++)
        {
            observed.Add(properties[index], rows[0][index]);
        }

        using var snapshot = new GraphRelationalMutationRow(source, observed, execution);

        return GraphRelationalAdjacencyState.ObserveOnline(snapshot, operation);
    }
}
