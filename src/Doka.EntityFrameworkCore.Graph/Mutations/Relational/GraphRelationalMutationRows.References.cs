namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalMutationRows
{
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

    internal static async Task CaptureKeysAsync(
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
}
