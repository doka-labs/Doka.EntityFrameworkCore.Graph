namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Shares canonical row resolution and creation binding while native equality remains in the store.</summary>
internal static class GraphRelationalMutationRows
{
    internal static async ValueTask RequireInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        var mapped = false;

        // WHY: Keep ordered index access to check configured instance sources in their frozen order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            mapped = true;

            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    null,
                    cancellationToken,
                    maximumRows: 1)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                row.Dispose();

                return;
            }
        }

        if (mapped)
        {
            throw new GraphReferenceException(GraphReferenceRole.Graph, "The required graph instance is absent.");
        }
    }

    internal static ValueTask<GraphRelationalMutationRow?> FindNodeAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey key,
        CancellationToken cancellationToken
    ) => FindAsync(store, graphKey, GraphSourceKind.Node, key, cancellationToken);

    internal static async ValueTask<GraphRelationalMutationRow?> FindAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKind kind,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? selected = null;

        try
        {
            // WHY: Keep ordered index access to resolve the first matching stored source before returning a row.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
            {
                var source = store.Binding.Descriptor.Sources[index];

                if (source.Kind != kind
                    && !(kind is GraphSourceKind.Node && source.Kind is GraphSourceKind.HostNode))
                {
                    continue;
                }

                if (kind is GraphSourceKind.Edge
                    && !store.Binding.Descriptor.IsMultigraph)
                {
                    var simple = GraphRelationalCanonicalIdentity.ReadSimpleKey(key);
                    await SelectSimpleAsync(source, simple.First, simple.Second, simple.Kind, cancellationToken)
                        .ConfigureAwait(false);

                    if (simple.Kind is EdgeKind.Undirected)
                    {
                        await SelectSimpleAsync(source, simple.Second, simple.First, simple.Kind, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    await SelectAsync(source, source.Key, key, null, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return selected;
        }
        catch
        {
            selected?.Dispose();

            throw;
        }

        async ValueTask SelectSimpleAsync(
            GraphSourceDescriptor source,
            GraphSourceKey first,
            GraphSourceKey second,
            EdgeKind edgeKind,
            CancellationToken operationCancellationToken
        )
        {
            var values = await StructureAsync(
                    store,
                    source,
                    graphKey,
                    null,
                    first,
                    second,
                    edgeKind,
                    operationCancellationToken)
                .ConfigureAwait(false);

            if (values is not null)
            {
                await SelectAsync(source, null, null, values, operationCancellationToken)
                    .ConfigureAwait(false);
            }
        }

        async ValueTask SelectAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor? identity,
            GraphKeyValue? value,
            IReadOnlyDictionary<IProperty, object?>? predicates,
            CancellationToken operationCancellationToken
        )
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    identity,
                    value,
                    predicates,
                    operationCancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(operationCancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: SelectAsync is awaited inside the outer try; only its unwound catch can release selected.
                // ReSharper disable once AccessToDisposedClosure
                if (selected is null)
                {
                    selected = row;

                    continue;
                }

                using (row)
                {
                    // WHY: The comparison finishes before the outer catch can release selected or this row ends.
                    // ReSharper disable once AccessToDisposedClosure
                    if (!await SamePhysicalAsync(store, selected, row, operationCancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A logical graph identity resolves to multiple physical owners.");
                    }
                }
            }
        }
    }

    internal static async ValueTask<bool> SamePhysicalAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow first,
        GraphRelationalMutationRow second,
        CancellationToken cancellationToken
    )
    {
        var correspondence = GraphRelationalPhysicalIdentity.Correspondence(first.Source, second.Source);

        if (correspondence is null)
        {
            return false;
        }

        var address = new Dictionary<IProperty, object?>(correspondence.Count);

        // WHY: Keep ordered index access to compare native coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            address.Add(pair.Second, first.Value(pair.First));
        }

        return await store
            .MatchAsync(second, address, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async ValueTask<Dictionary<IProperty, object?>?> StructureAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        GraphSourceKey? key,
        GraphSourceKey? first,
        GraphSourceKey? second,
        EdgeKind? kind,
        CancellationToken cancellationToken
    )
    {
        var values = new Dictionary<IProperty, object?>();

        if ((source.GraphKey is { } graph
                && !await BindAsync(graph, graphKey, cancellationToken)
                    .ConfigureAwait(false))
            || (source.Key is { } identity
                && key is not null
                && !await BindAsync(identity, key, cancellationToken)
                    .ConfigureAwait(false))
            || (source.SourceKey is { } from
                && first is not null
                && !await BindAsync(from, first, cancellationToken)
                    .ConfigureAwait(false))
            || (source.TargetKey is { } to
                && second is not null
                && !await BindAsync(to, second, cancellationToken)
                    .ConfigureAwait(false)))
        {
            return null;
        }

        if (kind is { } edgeKind
            && source.EdgeKind is { } property)
        {
            values.Add(
                property.Metadata,
                GraphRelationalOriginalIdentity.KindConstant(source, edgeKind)
                    .Value);
        }

        return values;

        async ValueTask<bool> BindAsync(
            GraphKeyDescriptor binding,
            GraphKeyValue value,
            CancellationToken operationCancellationToken
        )
        {
            var bound = await store
                .BindKeyAsync(source, binding, value, operationCancellationToken)
                .ConfigureAwait(false);

            if (bound is null)
            {
                return false;
            }

            // WHY: Merge bound coordinates as they are checked and stop at the first comparer-defined conflict.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var pair in bound)
            {
                if (!values.TryAdd(pair.Key, pair.Value)
                    && !pair
                        .Key
                        .GetKeyValueComparer()
                        .Equals(values[pair.Key], pair.Value))
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal static async ValueTask<bool> KeyMatchesAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        GraphKeyValue value,
        CancellationToken cancellationToken
    )
    {
        var expected = await store
            .BindKeyAsync(row.Source, key, value, cancellationToken)
            .ConfigureAwait(false);

        return expected is not null
            && await store
                .MatchAsync(row, expected, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Compares frozen scalar and canonical semantic inputs through the actual current native owner.</summary>
    internal static async ValueTask<bool> HasChangedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        return !await store
                .MatchAsync(after, before.Values, cancellationToken)
                .ConfigureAwait(false)
            || await StructureChangedAsync(store, before, after, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Compares frozen canonical structure through the actual current native owner.</summary>
    internal static async ValueTask<bool> StructureChangedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        for (var index = 0; index < 4; index++)
        {
            var key = index switch
            {
                0 => before.Source.GraphKey,
                1 => before.Source.Key,
                2 => before.Source.SourceKey,
                _ => before.Source.TargetKey,
            };

            if (key is null)
            {
                continue;
            }

            if (!before.TryGetKey(key, out var original)
                || original is null)
            {
                throw Invariant("A semantic comparison requires canonical keys captured before the Host effect.");
            }

            if (!await KeyMatchesAsync(
                    store,
                    after,
                    key,
                    GraphKeyValue.FromTracked(before.Source, key, original),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                return true;
            }
        }

        return before.Source.Kind is GraphSourceKind.Edge
            && await KindAsync(store, before, cancellationToken)
                .ConfigureAwait(false)
            != await KindAsync(store, after, cancellationToken)
                .ConfigureAwait(false);
    }

    internal static async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceAsync
        <TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphMutationBinding<TGraphKey> binding,
            GraphRelationalMutationRow row,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var from = await store
            .ReadKeyAsync<TNodeKey>(row, row.Source.SourceKey!, cancellationToken)
            .ConfigureAwait(false);

        var to = await store
            .ReadKeyAsync<TNodeKey>(row, row.Source.TargetKey!, cancellationToken)
            .ConfigureAwait(false);

        var kind = await KindAsync(store, row, cancellationToken)
            .ConfigureAwait(false);

        var key = binding.Descriptor.IsMultigraph
            ? await store
                .ReadKeyAsync<TEdgeKey>(row, row.Source.Key!, cancellationToken)
                .ConfigureAwait(false)
            : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, kind);

        return new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(binding.Graph, key, from, to, kind);
    }

    internal static async ValueTask<EdgeKind> KindAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        if (row.CapturedKind is { } captured)
        {
            return captured;
        }

        if (row.Source.EdgeKind is not { } property)
        {
            var kind = store.Binding.Descriptor.Kind is GraphKind.Undirected
                ? EdgeKind.Undirected
                : EdgeKind.Directed;

            row.CaptureKind(kind);

            return kind;
        }

        var directed = await Match(EdgeKind.Directed, cancellationToken)
            .ConfigureAwait(false);

        var undirected = await Match(EdgeKind.Undirected, cancellationToken)
            .ConfigureAwait(false);

        var resolved = true switch
        {
            _ when directed != undirected => directed switch
            {
                true => EdgeKind.Directed,
                _ => EdgeKind.Undirected,
            },
            _ => throw Invariant("An original edge has no unique mapped structural direction."),
        };

        row.CaptureKind(resolved);

        return resolved;

        ValueTask<bool> Match(
            EdgeKind kind,
            CancellationToken operationCancellationToken
        ) => store.MatchAsync(
            row,
            new Dictionary<IProperty, object?>
            {
                [property.Metadata] = GraphRelationalOriginalIdentity.KindConstant(row.Source, kind)
                    .Value,
            },
            operationCancellationToken);
    }

    internal static async ValueTask CaptureKeysAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        if (row.Source.Kind is GraphSourceKind.Edge)
        {
            _ = await KindAsync(store, row, cancellationToken)
                .ConfigureAwait(false);
        }

        for (var index = 0; index < 4; index++)
        {
            var key = index switch
            {
                0 => row.Source.GraphKey,
                1 => row.Source.Key,
                2 => row.Source.SourceKey,
                _ => row.Source.TargetKey,
            };

            if (key is not null)
            {
                row.CaptureKey(
                    key,
                    (await store
                        .ReadKeyAsync(row, key, cancellationToken)
                        .ConfigureAwait(false)).UntypedValue);
            }
        }
    }

    internal static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
