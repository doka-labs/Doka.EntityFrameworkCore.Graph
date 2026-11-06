namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves declared feature ownership through native equality, including undirected simple aliases.</summary>
internal static class GraphTemporalRows
{
    internal static async IAsyncEnumerable<GraphRelationalMutationRow> ReadOwnedAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationRow owner,
        [EnumeratorCancellation] CancellationToken token
    )
    {
        var key = GraphSourceScope.OwnerRole(source)
                .KeyBinding
            ?? throw GraphRelationalMutationRows.Invariant("A selected feature lost its complete owner relation.");

        var ownerKey = await GraphRelationalConfiguredValues
            .OwnerKeyAsync(store, owner, token)
            .ConfigureAwait(false);

        await foreach (var row in store
            .ReadRowsAsync(source, store.GraphKey, key, ownerKey, null, token)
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
            .ReadRowsAsync(source, store.GraphKey, key, reversed, null, token)
            .ConfigureAwait(false))
        {
            var matches = false;

            try
            {
                // WHY: Native equality decides whether a reverse alias was already returned.
                // CLR equality cannot prove that a converted or collated endpoint tuple is distinct.
                matches = await GraphRelationalMutationRows
                    .KeyMatchesAsync(store, row, key, ownerKey, token)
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

    internal static async ValueTask<Dictionary<IProperty, object?>> ChildValuesAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationRow owner,
        CancellationToken token
    )
    {
        var key = GraphSourceScope.OwnerRole(source)
            .KeyBinding!;

        var ownerKey = await GraphRelationalConfiguredValues
            .OwnerKeyAsync(store, owner, token)
            .ConfigureAwait(false);

        var bound = await store
                .BindKeyAsync(source, key, ownerKey, token)
                .ConfigureAwait(false)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The selected feature destination cannot represent its actual canonical owner.");

        var values = bound.ToDictionary(pair => pair.Key, pair => pair.Value);

        if (source.GraphKey is { } graph)
        {
            var scope = await store
                    .BindKeyAsync(source, graph, store.GraphKey, token)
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
