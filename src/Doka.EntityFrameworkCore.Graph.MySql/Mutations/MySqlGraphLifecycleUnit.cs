namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares actual protected lifecycle execution with edge children and the outer native boundary.</summary>
internal abstract class MySqlGraphLifecycleUnit<TGraphKey, TResult> : MySqlGraphEdgeWriter.Unit<TGraphKey, TResult>
    where TGraphKey : notnull
{
    private readonly List<MySqlGraphNativeProofGuard.Observation> _affected = [];

    private readonly Dictionary<MySqlGraphWriteProtection.ProtectedRow, MySqlGraphTemporalWritePlan> _ownedFeatures =
        new(ReferenceEqualityComparer.Instance);

    private bool _retiring;

    protected MySqlGraphLifecycleUnit(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    ) : base(binding, cancellationToken) { }

    protected virtual bool EndsInstance => false;

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    protected async Task ProtectAsync(
        MySqlGraphMutationScope scope,
        object operation,
        CancellationToken cancellationToken
    )
    {
        await ReadRuntimeAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        await ProtectSourceClosureAsync(scope, cancellationToken)
            .ConfigureAwait(false);

        Protection = await MySqlGraphWriteProtection
            .HostAsync(
                scope,
                Binding,
                OperationBinding.GraphInstance,
                operation,
                SourceGuard,
                cancellationToken)
            .ConfigureAwait(false);
    }

    protected async Task AffectAsync(
        MySqlGraphWriteProtection.ProtectedRow row,
        CancellationToken cancellationToken
    )
    {
        var observations = await RequireAffectedAsync(
                row.Source,
                row,
                static (current, property) =>
                    current.Value(property),
                cancellationToken)
            .ConfigureAwait(false);

        AddAffected(observations);
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    protected async Task AffectAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        var observations = await RequireAffectedAsync(
                source,
                values,
                static (current, property) =>
                    current.TryGetValue(property, out var value)
                        ? value
                        : throw new GraphQueryException(
                            GraphQueryFailureReason.UnsupportedCombination,
                            "A lifecycle write omitted a required affected proof-domain coordinate."),
                cancellationToken)
            .ConfigureAwait(false);

        AddAffected(observations);
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    protected async Task AffectReplacementAsync(
        MySqlGraphWriteProtection.ProtectedRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        await AffectAsync(row, cancellationToken)
            .ConfigureAwait(false);

        var observations = await RequireAffectedAsync(
                row.Source,
                (Row: row, Values: values),
                static (input, property) => input.Values.TryGetValue(property, out var value)
                    ? value
                    : input.Row.Value(property),
                cancellationToken)
            .ConfigureAwait(false);

        AddAffected(observations);
    }

    private void AddAffected(
        IReadOnlyList<MySqlGraphNativeProofGuard.Observation> observations
    )
    {
        // WHY: AddAffected appends observations entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < observations.Count; index++)
        {
            if (!_affected.Contains(observations[index]))
            {
                _affected.Add(observations[index]);
            }
        }
    }

    protected async Task PrepareLifecycleRetirementsAsync(
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows,
        CancellationToken cancellationToken
    )
    {
        var protection = Protection ?? throw Invalid("Lifecycle retirement has no actual protection.");

        // WHY: PrepareLifecycleRetirementsAsync walks rows in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var plan = await MySqlGraphTemporalWritePlan
                .CreateOwnerRemovalAsync(protection, rows[index], cancellationToken)
                .ConfigureAwait(false);

            Own(plan);

            if (!plan.Changed)
            {
                continue;
            }

            _ownedFeatures[rows[index]] = plan;
            await plan
                .RequireAffectedAsync(
                    async (source, values, operationCancellationToken) =>
                    {
                        await AffectAsync(source, values, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        await PrepareRetiredProofsAsync(rows, cancellationToken)
            .ConfigureAwait(false);

        _retiring = true;
    }

    /// <summary>Verifies feature-data effects without asserting a Host lifecycle transition.</summary>
    protected Task VerifyFeatureProofsAsync(
        bool changed,
        CancellationToken cancellationToken
    ) => VerifyProofsAsync(
        changed
            ? _affected
            : null,
        cancellationToken);

    protected async Task VerifyLifecycleProofsAsync(
        bool changed,
        CancellationToken cancellationToken
    )
    {
        if (!EndsInstance)
        {
            await Protection!
                .RequireHostInstanceAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (changed)
        {
            await MySqlGraphVersions
                .VerifyMappedInstanceAsync(Protection!, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_retiring)
        {
            await VerifyRetiredProofsAsync(_affected, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await VerifyProofsAsync(
                    changed
                        ? _affected
                        : null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    protected async Task DeleteOriginalAsync<TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.ProtectedRow row,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = Protection ?? throw Invalid("A lifecycle deletion has no actual protection.");
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? reference = null;

        if (MySqlGraphMutationGroup.Find(Binding) is { CaptureDirect: true })
        {
            var endpoints = await protection
                .ReadOriginalEndpointsAsync(
                    row.Source,
                    row.Root,
                    row.Values,
                    cancellationToken)
                .ConfigureAwait(false);

            Exception? failure = null;

            try
            {
                var from = Canonical<TNodeKey>(endpoints.From);
                var to = Canonical<TNodeKey>(endpoints.To);
                var key = Binding.Descriptor.IsMultigraph
                    ? Canonical<TEdgeKey>(row)
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

                reference = new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding.Graph,
                    key,
                    from,
                    to,
                    endpoints.Kind);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(endpoints.Release(failure));
        }

        await DeleteAsync(row, cancellationToken)
            .ConfigureAwait(false);

        if (reference is { } removed)
        {
            await MySqlGraphMutationGroup
                .Record(
                    protection.Frame,
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        0,
                        GraphDirectEdgeChangeKind.Removed,
                        removed),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static TKey Canonical<TKey>(
        MySqlGraphWriteProtection.ProtectedRow row
    )
        where TKey : notnull
    {
        var key = row.Source.Key ?? throw Invalid("The actual lifecycle row has no canonical identity.");

        return MySqlGraphProjection.Compose<TKey>(key, row.Root.Components(key, row.Values));
    }

    /// <summary>
    /// Deletes the graph-owned feature rows planned for a retiring owner before the owner itself, or before the Host
    /// callback that removes it.
    /// </summary>
    protected async Task DeleteOwnedFeaturesAsync(
        MySqlGraphWriteProtection.ProtectedRow row,
        CancellationToken cancellationToken
    )
    {
        if (_ownedFeatures.Remove(row, out var plan))
        {
            await plan
                .ApplyAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    protected async Task DeleteAsync(
        MySqlGraphWriteProtection.ProtectedRow row,
        CancellationToken cancellationToken
    )
    {
        var protection = Protection ?? throw Invalid("A lifecycle deletion has no actual protection.");

        await DeleteOwnedFeaturesAsync(row, cancellationToken)
            .ConfigureAwait(false);

        var table = new MySqlGraphMutationTable(
            row.Source.Metadata,
            Binding.Context.GetService<ISqlGenerationHelper>());

        if (row.Source.Kind is GraphSourceKind.Edge
            && Binding.Descriptor.Adjacency is not null)
        {
            await MySqlGraphAdjacencyStore
                .RemoveOriginalAsync(
                    protection,
                    row.Source,
                    row.Root,
                    row.Values,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await MySqlGraphVersions
            .RetirePrivateAsync(protection, row, cancellationToken)
            .ConfigureAwait(false);

        var affected = await table
            .DeleteAsync(protection, protection.LifecycleAddress(row), cancellationToken)
            .ConfigureAwait(false);

        if (affected != 1)
        {
            throw Invalid("Lifecycle deletion did not affect exactly its protected physical row.");
        }

        await protection
            .RequireLifecycleDeletedAsync(row, cancellationToken)
            .ConfigureAwait(false);
    }

    protected async ValueTask<IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow>> CaptureSourcesAsync(
        GraphSourceKind kind,
        CancellationToken cancellationToken
    )
    {
        var protection = Protection ?? throw Invalid("Lifecycle capture has no actual protection.");
        List<MySqlGraphWriteProtection.ProtectedRow> rows = [];
        var stored = new HashSet<MySqlGraphStoredRowIdentity>();

        // WHY: CaptureSourcesAsync walks Binding.Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
        {
            var source = Binding.Descriptor.Sources[index];

            if (source.Kind != kind)
            {
                continue;
            }

            var captured = await protection
                .LifecycleSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);

            // WHY: CaptureSourcesAsync appends captured entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var row = 0; row < captured.Count; row++)
            {
                if (stored.Add(protection.LifecycleStoredIdentity(captured[row])))
                {
                    rows.Add(captured[row]);
                }
            }
        }

        return rows;
    }

    protected static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
