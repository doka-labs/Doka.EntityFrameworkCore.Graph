namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphEdgeWriter
{
    internal static Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new CreateUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            input,
            cancellationToken),
        cancellationToken);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Shares native source/structural binding between rowwise and bundled original readback.</summary>
    private static async ValueTask<(GraphSourceDescriptor Source, IReadOnlyDictionary<IProperty, object?> Values)>
        SelectGeneratedSourceAsync(
            MySqlGraphWriteProtection protection,
            GraphMutationValues.IInput? input,
            EdgeKind kind,
            CancellationToken cancellationToken
        )
    {
        GraphSourceDescriptor? selected = null;
        IReadOnlyDictionary<IProperty, object?>? structure = null;

        // WHY: SelectGeneratedSourceAsync walks protection.Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
        {
            var source = protection.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge
                || (input is not null && !input.IsMapped(source)))
            {
                continue;
            }

            var candidate = await protection
                .BindGeneratedValuesAsync(source, kind, cancellationToken)
                .ConfigureAwait(false);

            if (candidate is null)
            {
                continue;
            }

            if (selected is not null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "More than one mapped source owns this generated edge creation.");
            }

            selected = source;
            structure = candidate;
        }

        if (selected is null
            || structure is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "No mapped native source can produce this independent edge identity.");
        }

        return (selected, structure);
    }

    internal static async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphMutationBinding<TGraphKey> binding,
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow original,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var endpoints = await protection
            .ReadOriginalEndpointsAsync(
                original.Source,
                original.Root,
                original.Values,
                cancellationToken)
            .ConfigureAwait(false);

        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> reference = default;
        Exception? failure = null;

        try
        {
            var from = Canonical<TNodeKey>(endpoints.From);
            var to = Canonical<TNodeKey>(endpoints.To);
            var key = binding.Descriptor.IsMultigraph
                ? Canonical<TEdgeKey>(original)
                : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

            reference = new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(binding.Graph, key, from, to, endpoints.Kind);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);

        return reference;
    }

    private sealed class CreateUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphMutationValues.IInput? _input;
        private readonly GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal CreateUnit(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
            _input = input;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = await MySqlGraphWriteProtection
                .GeneratedAsync(
                    scope,
                    _request,
                    SourceGuard,
                    OwnProtection,
                    cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Instance,
                    OperationBinding.GraphInstance,
                    cancellationToken)
                .ConfigureAwait(false);

            var kind = OperationBinding.ResolveKind(_request.Structure);
            var (selected, structure) = await SelectGeneratedSourceAsync(Protection, _input, kind, cancellationToken)
                .ConfigureAwait(false);

            Claims = _input?.Read(selected, Execution);
            var values = GraphMutationValues.CreationValues(selected, structure, Claims?.Values);
            var affectedProofs = await RequireAffectedAsync(
                    selected,
                    values,
                    static (input, property) =>
                        input.TryGetValue(property, out var value)
                            ? value
                            : throw UnprotectedDomain(),
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var table = new MySqlGraphMutationTable(
                selected.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var locator = await table
                .InsertReturningAsync(Protection, values, cancellationToken)
                .ConfigureAwait(false);

            var original = await Protection
                .ReadGeneratedOriginalAsync(selected, locator, kind, cancellationToken)
                .ConfigureAwait(false);

            if (Claims is not null)
            {
                await Claims
                    .RequireMatchAsync(Protection, original, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        Protection,
                        selected,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    Protection,
                    original,
                    cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .RefreshPrivateAsync(Protection, original, true, cancellationToken)
                .ConfigureAwait(false);

            await VerifyProofsAsync(affectedProofs, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphMutationGroup
                .Record(
                    scope,
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        0,
                        GraphDirectEdgeChangeKind.Added,
                        reference),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return reference;
        }
    }
}
