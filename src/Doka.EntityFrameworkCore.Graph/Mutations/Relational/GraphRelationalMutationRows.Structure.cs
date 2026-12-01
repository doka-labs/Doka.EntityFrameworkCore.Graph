namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalMutationRows
{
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
}
