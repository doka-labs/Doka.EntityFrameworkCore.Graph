namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalAdjacencyState
{
    private static async ValueTask<Endpoints> EndpointsAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        CancellationToken cancellationToken
    )
    {
        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, original, cancellationToken)
            .ConfigureAwait(false);

        var source = original.Source;
        var first = await store
            .ReadKeyAsync(original, source.SourceKey!, cancellationToken)
            .ConfigureAwait(false);

        var second = await store
            .ReadKeyAsync(original, source.TargetKey!, cancellationToken)
            .ConfigureAwait(false);

        GraphRelationalMutationRow? from = null;
        GraphRelationalMutationRow? to = null;

        try
        {
            from = await FindNodeAsync(store, first, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("An original endpoint is outside the participating node population.");

            to = await FindNodeAsync(store, second, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("An original endpoint is outside the participating node population.");

            await GraphRelationalMutationRows
                .CaptureKeysAsync(store, from, cancellationToken)
                .ConfigureAwait(false);

            await GraphRelationalMutationRows
                .CaptureKeysAsync(store, to, cancellationToken)
                .ConfigureAwait(false);

            var kind = await GraphRelationalMutationRows
                .KindAsync(store, original, cancellationToken)
                .ConfigureAwait(false);

            var self = await GraphRelationalMutationRows
                .KeyMatchesAsync(store, to, to.Source.Key!, first, cancellationToken)
                .ConfigureAwait(false);

            var arcs = GraphArcSet.Create(store.Binding.Descriptor.Rules, kind, self);
            await RequireLogicalOwnerAsync(store, original, first, second, kind, cancellationToken)
                .ConfigureAwait(false);

            return new Endpoints(from, to, kind, arcs);
        }
        catch
        {
            from?.Dispose();
            to?.Dispose();

            throw;
        }
    }

    internal static ValueTask<GraphRelationalMutationRow?> FindParticipatingNodeAsync(
        GraphRelationalMutationStore store,
        GraphSourceKey key,
        CancellationToken cancellationToken
    ) => FindNodeAsync(store, key, cancellationToken);

    private static async ValueTask<GraphRelationalMutationRow?> FindNodeAsync(
        GraphRelationalMutationStore store,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? found = null;

        try
        {
            var sources = store.Binding.Descriptor.Sources;

            // WHY: Keep ordered index access to resolve a canonical node in the existing node-source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];

                if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadRowsAsync(
                        source,
                        source.Key,
                        key,
                        null,
                        cancellationToken,
                        maximumRows: 2)

                    // WHY: ReadRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (found is null)
                    {
                        found = row;

                        continue;
                    }

                    using (row)
                    {
                        if (!await GraphRelationalMutationRows
                            .SamePhysicalAsync(store, found, row, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw Invalid("A canonical node resolves to multiple physical population owners.");
                        }
                    }
                }
            }

            return found;
        }
        catch
        {
            found?.Dispose();

            throw;
        }
    }

    private static async Task RequireLogicalOwnerAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        var named = store.Binding.Descriptor.IsMultigraph;
        var key = named
            ? await store
                .ReadKeyAsync(original, original.Source.Key!, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var sources = store.Binding.Descriptor.Sources;
        var claim = new LogicalClaim(first, second, key, kind);

        // WHY: Keep ordered index access to resolve logical owners in the existing edge-source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            await RequireSourceClaimAsync(store, original, source, claim, cancellationToken)
                .ConfigureAwait(false);

            if (!named
                && kind is EdgeKind.Undirected)
            {
                await RequireSourceClaimAsync(
                        store,
                        original,
                        source,
                        claim with
                        {
                            First = second,
                            Second = first,
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task RequireSourceClaimAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        GraphSourceDescriptor source,
        LogicalClaim claim,
        CancellationToken cancellationToken
    )
    {
        var named = store.Binding.Descriptor.IsMultigraph;
        var values = named
            ? null
            : await GraphRelationalMutationRows
                .StructureAsync(
                    store,
                    source,
                    store.GraphKey,
                    null,
                    claim.First,
                    claim.Second,
                    claim.Kind,
                    cancellationToken)
                .ConfigureAwait(false);

        if (!named
            && values is null)
        {
            return;
        }

        await foreach (var row in store
            .ReadRowsAsync(
                source,
                named
                    ? source.Key
                    : null,
                claim.Key,
                values,
                cancellationToken,
                maximumRows: 2)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            {
                if (!await GraphRelationalMutationRows
                    .SamePhysicalAsync(store, original, row, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("One logical edge resolves to multiple independent physical originals.");
                }
            }
        }
    }

    // WHY: The bounded value aggregate avoids a captured asynchronous closure for every original/source pair.
    private readonly record struct LogicalClaim(
        GraphSourceKey First,
        GraphSourceKey Second,
        GraphSourceKey? Key,
        EdgeKind Kind
    );

    private sealed class Endpoints : IDisposable
    {
        public Endpoints(
            GraphRelationalMutationRow from,
            GraphRelationalMutationRow to,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            From = from;
            To = to;
            Kind = kind;
            Arcs = arcs;
        }

        internal GraphRelationalMutationRow From { get; }
        internal GraphRelationalMutationRow To { get; }
        internal EdgeKind Kind { get; }
        internal GraphArcSet Arcs { get; }

        public void Dispose()
        {
            From.Dispose();
            To.Dispose();
        }
    }
}
