namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares canonical row resolution and creation binding while native equality remains in the store.</summary>
internal static class GraphRelationalMutationRows
{
    internal static async ValueTask RequireInstanceAsync(
        GraphRelationalMutationStore store,
        object graphKey,
        CancellationToken token
    )
    {
        var mapped = false;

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
                    graphKey,
                    null,
                    null,
                    null,
                    token,
                    maximumRows: 1)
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
        object graphKey,
        object key,
        CancellationToken token
    ) =>
        FindAsync(store, graphKey, GraphSourceKind.Node, key, token);

    internal static async ValueTask<GraphRelationalMutationRow?> FindAsync(
        GraphRelationalMutationStore store,
        object graphKey,
        GraphSourceKind kind,
        object key,
        CancellationToken token
    )
    {
        GraphRelationalMutationRow? selected = null;

        try
        {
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
                    await SelectSimpleAsync(source, simple.First, simple.Second, simple.Kind, token)
                        .ConfigureAwait(false);

                    if (simple.Kind is EdgeKind.Undirected)
                    {
                        await SelectSimpleAsync(source, simple.Second, simple.First, simple.Kind, token)
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    await SelectAsync(source, source.Key, key, null, token)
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
            object first,
            object second,
            EdgeKind edgeKind,
            CancellationToken operationToken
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
                    operationToken)
                .ConfigureAwait(false);

            if (values is not null)
            {
                await SelectAsync(source, null, null, values, operationToken)
                    .ConfigureAwait(false);
            }
        }

        async ValueTask SelectAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor? identity,
            object? value,
            IReadOnlyDictionary<IProperty, object?>? predicates,
            CancellationToken operationToken
        )
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    graphKey,
                    identity,
                    value,
                    predicates,
                    operationToken,
                    maximumRows: 2)
                .ConfigureAwait(false))
            {
                if (selected is null)
                {
                    selected = row;

                    continue;
                }

                using (row)
                {
                    if (!await SamePhysicalAsync(store, selected, row, operationToken)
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
        CancellationToken token
    )
    {
        var correspondence = GraphRelationalPhysicalIdentity.Correspondence(first.Source, second.Source);

        if (correspondence is null)
        {
            return false;
        }

        var address = new Dictionary<IProperty, object?>(correspondence.Count);

        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            address.Add(pair.Second, first.Value(pair.First));
        }

        return await store
            .MatchAsync(second, address, token)
            .ConfigureAwait(false);
    }

    internal static async ValueTask<Dictionary<IProperty, object?>?> StructureAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        object graphKey,
        object? key,
        object? first,
        object? second,
        EdgeKind? kind,
        CancellationToken token
    )
    {
        var values = new Dictionary<IProperty, object?>();

        if ((source.GraphKey is { } graph
                && !await BindAsync(graph, graphKey, token)
                    .ConfigureAwait(false))
            || (source.Key is { } identity
                && key is not null
                && !await BindAsync(identity, key, token)
                    .ConfigureAwait(false))
            || (source.SourceKey is { } from
                && first is not null
                && !await BindAsync(from, first, token)
                    .ConfigureAwait(false))
            || (source.TargetKey is { } to
                && second is not null
                && !await BindAsync(to, second, token)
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
            object value,
            CancellationToken operationToken
        )
        {
            var bound = await store
                .BindKeyAsync(source, binding, value, operationToken)
                .ConfigureAwait(false);

            if (bound is null)
            {
                return false;
            }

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
        object value,
        CancellationToken token
    )
    {
        var expected = await store
            .BindKeyAsync(row.Source, key, value, token)
            .ConfigureAwait(false);

        return expected is not null
            && await store
                .MatchAsync(row, expected, token)
                .ConfigureAwait(false);
    }

    /// <summary>Compares frozen scalar and canonical semantic inputs through the actual current native owner.</summary>
    internal static async ValueTask<bool> HasChangedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken token
    )
    {
        return !await store
                .MatchAsync(after, before.Values, token)
                .ConfigureAwait(false)
            || await StructureChangedAsync(store, before, after, token)
                .ConfigureAwait(false);
    }

    /// <summary>Compares frozen canonical structure through the actual current native owner.</summary>
    internal static async ValueTask<bool> StructureChangedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken token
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

            if (!await KeyMatchesAsync(store, after, key, original, token)
                .ConfigureAwait(false))
            {
                return true;
            }
        }

        return before.Source.Kind is GraphSourceKind.Edge
            && await KindAsync(store, before, token)
                .ConfigureAwait(false)
            != await KindAsync(store, after, token)
                .ConfigureAwait(false);
    }

    internal static async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ReferenceAsync
        <TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphMutationBinding<TGraphKey> binding,
            GraphRelationalMutationRow row,
            CancellationToken token
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var from = (TNodeKey)await store
            .ReadKeyAsync(row, row.Source.SourceKey!, token)
            .ConfigureAwait(false);

        var to = (TNodeKey)await store
            .ReadKeyAsync(row, row.Source.TargetKey!, token)
            .ConfigureAwait(false);

        var kind = await KindAsync(store, row, token)
            .ConfigureAwait(false);

        var key = binding.Descriptor.IsMultigraph
            ? (TEdgeKey)await store
                .ReadKeyAsync(row, row.Source.Key!, token)
                .ConfigureAwait(false)
            : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, kind);

        return new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(binding.Graph, key, from, to, kind);
    }

    internal static async ValueTask<EdgeKind> KindAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken token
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

        var directed = await Match(EdgeKind.Directed, token)
            .ConfigureAwait(false);

        var undirected = await Match(EdgeKind.Undirected, token)
            .ConfigureAwait(false);

        var resolved = directed != undirected
            ? directed
                ? EdgeKind.Directed
                : EdgeKind.Undirected
            : throw Invariant("An original edge has no unique mapped structural direction.");

        row.CaptureKind(resolved);

        return resolved;

        ValueTask<bool> Match(
            EdgeKind kind,
            CancellationToken operationToken
        ) => store.MatchAsync(
            row,
            new Dictionary<IProperty, object?>
            {
                [property.Metadata] = GraphRelationalOriginalIdentity.KindConstant(row.Source, kind)
                    .Value,
            },
            operationToken);
    }

    internal static async ValueTask CaptureKeysAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken token
    )
    {
        if (row.Source.Kind is GraphSourceKind.Edge)
        {
            _ = await KindAsync(store, row, token)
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
                    await store
                        .ReadKeyAsync(row, key, token)
                        .ConfigureAwait(false));
            }
        }
    }

    internal static GraphMutationRejectedException Invariant(
        string message
    ) =>
        new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
