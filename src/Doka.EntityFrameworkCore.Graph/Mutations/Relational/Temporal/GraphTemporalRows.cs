namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Resolves declared feature ownership through native equality, including undirected simple aliases.</summary>
internal static class GraphTemporalRows
{
    internal static async IAsyncEnumerable<GraphRelationalMutationRow> ReadOwnedAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationRow owner,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var key = GraphSourceScope.OwnerRole(source)
                .KeyBinding
            ?? throw GraphRelationalMutationRows.Invariant("A selected feature lost its complete owner relation.");

        var ownerKey = await GraphRelationalConfiguredValues
            .OwnerKeyAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        await foreach (var row in store
            .ReadRowsAsync(source, key, ownerKey, null, cancellationToken)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return row;
        }

        if (owner.Source.Kind is not GraphSourceKind.Edge
            || store.Binding.Descriptor.IsMultigraph)
        {
            yield break;
        }

        var simple = GraphRelationalCanonicalIdentity.ReadSimpleKey(ownerKey);

        if (simple.Kind is not EdgeKind.Undirected)
        {
            yield break;
        }

        var reversed = GraphRelationalCanonicalIdentity.CreateSimpleKey(
            key.CanonicalType,
            simple.Second,
            simple.First,
            simple.Kind);

        await foreach (var row in store
            .ReadRowsAsync(source, key, reversed, null, cancellationToken)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            bool matches;

            try
            {
                // WHY: Native equality decides whether a reverse alias was already returned.
                // CLR equality cannot prove that a converted or collated endpoint tuple is distinct.
                matches = await GraphRelationalMutationRows
                    .KeyMatchesAsync(store, row, key, ownerKey, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                row.Dispose();

                throw;
            }

            if (matches)
            {
                row.Dispose();

                continue;
            }

            yield return row;
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal static async ValueTask<Dictionary<IProperty, object?>> ChildValuesAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationRow owner,
        CancellationToken cancellationToken
    )
    {
        var key = GraphSourceScope.OwnerRole(source)
            .KeyBinding!;

        var ownerKey = await GraphRelationalConfiguredValues
            .OwnerKeyAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        var bound = await store
                .BindKeyAsync(source, key, ownerKey, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The selected feature destination cannot represent its actual canonical owner.");

        var values = bound.ToDictionary(pair => pair.Key, pair => pair.Value);

        if (source.GraphKey is { } graph)
        {
            var scope = await store
                    .BindKeyAsync(source, graph, store.GraphKey, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw GraphRelationalMutationRows.Invariant("A feature destination lost its complete graph scope.");

            foreach (var pair in scope)
            {
                if (values.TryGetValue(pair.Key, out var existing)
                    && !pair
                        .Key
                        .GetKeyValueComparer()
                        .Equals(existing, pair.Value))
                {
                    throw GraphRelationalMutationRows.Invariant("A feature destination has conflicting mapped roles.");
                }

                values[pair.Key] = pair.Value;
            }
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            values[discriminator] = source.Metadata.GetDiscriminatorValue();
        }

        return values;
    }
}
