namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    internal override IAsyncEnumerable<GraphRelationalMutationRow> ReadRowsAsync(
        GraphSourceDescriptor source,
        object graphKey,
        GraphKeyDescriptor? key,
        object? keyValue,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken,
        int? maximumRows = null
    ) => ReadRowsCoreAsync(
        source,
        graphKey,
        key,
        keyValue,
        predicates,
        chargeWork: false,
        maximumRows: maximumRows,
        cancellationToken: cancellationToken);

    internal override IAsyncEnumerable<GraphRelationalMutationRow> ReadScanRowsAsync(
        GraphSourceDescriptor source,
        object graphKey,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken
    ) => ReadRowsCoreAsync(
        source,
        graphKey,
        null,
        null,
        predicates,
        chargeWork: true,
        maximumRows: null,
        cancellationToken: cancellationToken);

    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadRowsCoreAsync(
        GraphSourceDescriptor source,
        object graphKey,
        GraphKeyDescriptor? key,
        object? keyValue,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        bool chargeWork,
        int? maximumRows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (maximumRows is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRows));
        }

        Validate(cancellationToken);
        RequireSource(source);
        await EnsureNativeDomainsAsync(source, cancellationToken)
            .ConfigureAwait(false);

        if (Binding.Descriptor.Sources.Any(actual => ReferenceEquals(actual, source))
            && GraphSourceScope.RequiresOwnerImage(Binding.Descriptor, source))
        {
            await foreach (var owned in ReadOpaqueOwnedAsync(
                    source,
                    graphKey,
                    key,
                    keyValue,
                    predicates,
                    chargeWork,
                    maximumRows,
                    cancellationToken)

                // WHY: ReadOpaqueOwnedAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return owned;
            }

            yield break;
        }

        var root = Root(source, graphKey);

        if (key is not null)
        {
            if (keyValue is null)
            {
                throw Invariant("An addressed row read requires its complete canonical operand.");
            }

            var addressed = await KeyRootAsync(root, source, key, keyValue, cancellationToken)
                .ConfigureAwait(false);

            if (addressed is null)
            {
                yield break;
            }

            root = addressed;
        }

        if (predicates is not null)
        {
            root = Where(root, predicates);
        }

        await foreach (var row in ReadRootAsync(
                source,
                root,
                cancellationToken,
                chargeWork: chargeWork,
                maximumRows: maximumRows)

            // WHY: ReadRootAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return row;
        }
    }

    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadRootAsync(
        GraphSourceDescriptor source,
        IQueryable root,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null,
        bool chargeWork = false,
        int? maximumRows = null
    )
    {
        var table = Table(source);
        var properties = GraphRelationalMutationSelection.Snapshot(Binding.Descriptor, source.Metadata);

        if (additionalProperties is { Count: > 0 })
        {
            properties = properties
                .Concat(additionalProperties)
                .Distinct()
                .ToArray();
        }

        if (properties.Any(property => !table.Properties.Contains(property)))
        {
            throw Invariant("A snapshot field is outside this actual physical source's mapped columns.");
        }

        var row = Expression.Parameter(root.ElementType, "protectedGraphRow");
        var projection = Expression.NewArrayInit(
            typeof(object),
            properties.Select(property =>
                Expression.Convert(GraphRelationalProjection.Property(row, property), typeof(object))));

        object?[]? after = null;
        var ownsPosition = false;
        var returned = 0;

        try
        {
            while (true)
            {
                Validate(cancellationToken);
                var selected = after is null
                    ? root
                    : ReadPlatform.SeekAfter(Binding.Context, root, source, table.Locator, after);

                selected = GraphRelationalSourceQuery.Ordered(selected, table.Locator);
                var query = GraphRelationalSourceQuery.Select<object?[]>(selected, Expression.Lambda(projection, row));
                var capacity = maximumRows is { } maximum
                    ? Math.Min(128, maximum - returned)
                    : 128;

                if (chargeWork && Execution.RemainingTransitions is { } work)
                {
                    if (work == 0)
                    {
                        var more = await query
                            .AnyAsync(cancellationToken)
                            .ConfigureAwait(false);

                        Validate(cancellationToken);

                        if (more)
                        {
                            Execution.AcquireTransition();
                        }

                        yield break;
                    }

                    capacity = (int)Math.Min(capacity, work);
                }

                if (Execution.RemainingRetainedRecords is { } remaining)
                {
                    // WHY: The closed page and its next detached row overlap. Filling the whole
                    // budget with transport rows would reject a stream that can advance in smaller pages.
                    capacity = (int)Math.Min(capacity, Math.Max(0, remaining - properties.Count - 3L));
                }

                using var page = await GraphRelationalRows<object?[]>
                    .ReadAsync(
                        query,
                        Execution,
                        capacity,
                        cancellationToken)
                    .ConfigureAwait(false);

                Validate(cancellationToken);

                if (page is null
                    || page.Count == 0)
                {
                    yield break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    Validate(cancellationToken);

                    if (chargeWork)
                    {
                        Execution.AcquireTransition();
                    }

                    var values = new Dictionary<IProperty, object?>(properties.Count);

                    for (var component = 0; component < properties.Count; component++)
                    {
                        values.Add(properties[component], page[index][component]);
                    }

                    // WHY: EF has closed its native reader before this yield. Consumers may issue
                    // writes and canonical-key lookups on the same transaction without MARS.
                    var detached = new GraphRelationalMutationRow(source, values, Execution);

                    try
                    {
                        await _dialect
                            .ProtectReadRowAsync(Lease, detached, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        detached.Dispose();

                        throw;
                    }

                    yield return detached;
                    returned++;
                }

                if ((maximumRows is { } limit && returned >= limit)
                    || page.Count < page.Capacity)
                {
                    yield break;
                }

                if (!ownsPosition)
                {
                    Execution.Retain(1);
                    ownsPosition = true;
                }

                var previous = after;
                var last = page[page.Count - 1];
                after = new object?[table.Locator.Count];

                for (var component = 0; component < table.Locator.Count; component++)
                {
                    var propertyIndex = IndexOf(properties, table.Locator[component]);
                    after[component] = GraphRelationalProjection.Snapshot(
                        table.Locator[component],
                        last[propertyIndex]);
                }

                if (previous is not null)
                {
                    Array.Clear(previous);
                }
            }
        }
        finally
        {
            if (after is not null)
            {
                Array.Clear(after);
            }

            if (ownsPosition)
            {
                Execution.Release(1);
            }
        }
    }

    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadOpaqueOwnedAsync(
        GraphSourceDescriptor source,
        object graphKey,
        GraphKeyDescriptor? key,
        object? keyValue,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        bool chargeWork,
        int? maximumRows,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var returned = 0;
        var chain = GraphSourceScope.Resolve(Binding.Descriptor, source);
        var parent = chain[1];
        var role = GraphSourceScope.OwnerRole(source);
        var ownerKey = role.KeyBinding!;

        await foreach (var parentRow in ReadRowsCoreAsync(
                parent,
                graphKey,
                null,
                null,
                null,
                chargeWork,
                maximumRows: null,
                cancellationToken: cancellationToken)

            // WHY: ReadRowsCoreAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using var original = parentRow;
            var identity = await OwnerKeyAsync(original, cancellationToken)
                .ConfigureAwait(false);

            var ordinary = GraphRelationalSourceQuery.Root(Binding.Context, source, graphKey, _nativeDomains);
            var root = await KeyRootAsync(ordinary, source, ownerKey, identity, cancellationToken)
                .ConfigureAwait(false);

            if (root is null)
            {
                continue;
            }

            if (key is not null)
            {
                var requested = await KeyRootAsync(
                        root,
                        source,
                        key,
                        keyValue
                        ?? throw Invariant("An addressed owner read has no complete key."),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (requested is null)
                {
                    continue;
                }

                root = requested;
            }

            if (predicates is not null)
            {
                root = Where(root, predicates);
            }

            await foreach (var child in ReadRootAsync(
                    source,
                    root,
                    cancellationToken,
                    chargeWork: chargeWork,
                    maximumRows: maximumRows is { } maximum
                        ? maximum - returned
                        : null)

                // WHY: ReadRootAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return child;
                returned++;

                if (maximumRows is { } limit
                    && returned >= limit)
                {
                    yield break;
                }
            }
        }
    }

    private async ValueTask<IQueryable?> KeyRootAsync(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        object value,
        CancellationToken cancellationToken
    )
    {
        var claims = await BindKeyAsync(source, key, value, cancellationToken)
            .ConfigureAwait(false);

        if (claims is null)
        {
            return null;
        }

        if (!Binding.Descriptor.IsMultigraph
            && GraphSourceScope.IsAuxiliary(source.Kind)
            && ReferenceEquals(
                GraphSourceScope.OwnerRole(source)
                    .KeyBinding,
                key)
            && Binding.Descriptor.Sources.FirstOrDefault(parent => parent.Path == source.OwnerPath)
                    ?.Kind
                is GraphSourceKind.Edge)
        {
            var parts = GraphRelationalCanonicalIdentity.ReadSimpleKey(value);

            if (parts.Kind is EdgeKind.Undirected)
            {
                var reverse = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                    key.CanonicalType,
                    parts.Second,
                    parts.First,
                    parts.Kind);

                var reverseClaims = await BindKeyAsync(source, key, reverse, cancellationToken)
                    .ConfigureAwait(false);

                if (reverseClaims is not null)
                {
                    var row = Expression.Parameter(root.ElementType, "symmetricOwner");
                    var predicate = Expression.OrElse(Claims(row, claims), Claims(row, reverseClaims));

                    return GraphRelationalSourceQuery.Where(root, Expression.Lambda(predicate, row));
                }
            }
        }

        return Where(root, claims);
    }

    private IQueryable Root(
        GraphSourceDescriptor source,
        object graphKey
    )
    {
        var root = GraphRelationalSourceQuery.Root(Binding.Context, source, graphKey, _nativeDomains);

        if (!GraphSourceScope.IsAuxiliary(source.Kind)
            || source.GraphKey is not null)
        {
            return root;
        }

        var chain = GraphSourceScope.Resolve(Binding.Descriptor, source);
        var parent = chain[1];
        var row = Expression.Parameter(root.ElementType, "scopedAuxiliary");
        var owner = Expression.Parameter(parent.Metadata.ClrType, "scopedOwner");
        var match = GraphRelationalCanonicalIdentity.FeatureOwner(
            Binding.Descriptor,
            parent,
            owner,
            GraphSourceScope.OwnerRole(source),
            row,
            candidate => Root(candidate, graphKey));

        var scoped = GraphRelationalSourceQuery.Any(Root(parent, graphKey), Expression.Lambda(match, owner));

        return GraphRelationalSourceQuery.Where(root, Expression.Lambda(scoped, row));
    }

    private static IQueryable Where(
        IQueryable root,
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var row = Expression.Parameter(root.ElementType, "nativeGraphClaims");

        return GraphRelationalSourceQuery.Where(root, Expression.Lambda(Claims(row, values), row));
    }

    private static Expression Claims(
        Expression row,
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        Expression predicate = Expression.Constant(true);

        // WHY: Fold dictionary claims into one native predicate without changing their evaluation order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var pair in values)
        {
            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(row, pair.Key),
                    GraphRelationalProjection.Parameter(pair.Value, pair.Key.ClrType)));
        }

        return predicate;
    }

    private GraphRelationalMutationTable Table(
        GraphSourceDescriptor source
    )
    {
        // WHY: This cache belongs to the original operation, so bulk rows reuse physical layouts
        // without a global model cache retaining a scoped Host service or its context.
        var tables = _owner._tables ??=
            new Dictionary<IEntityType, GraphRelationalMutationTable>(ReferenceEqualityComparer.Instance);

        if (!tables.TryGetValue(source.Metadata, out var table))
        {
            table = new GraphRelationalMutationTable(
                source.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            tables.Add(source.Metadata, table);
        }

        return table;
    }

    private void RequireSource(
        GraphSourceDescriptor source
    )
    {
        if (!GraphRelationalMutationPhysicalSources.IsCaptured(Binding.Descriptor, source))
        {
            throw Invariant("A native mutation row requires its actual source from the captured definition.");
        }
    }

    private static int IndexOf(
        IReadOnlyList<IProperty> properties,
        IProperty property
    )
    {
        for (var index = 0; index < properties.Count; index++)
        {
            if (ReferenceEquals(properties[index], property))
            {
                return index;
            }
        }

        throw Invariant("A native projection omitted a complete physical locator component.");
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
