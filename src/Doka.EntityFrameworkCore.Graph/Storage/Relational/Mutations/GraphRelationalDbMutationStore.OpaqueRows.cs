namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationStore
{
    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadOpaqueOwnedAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor? key,
        GraphKeyValue? keyValue,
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

            var ordinary = GraphRelationalSourceQuery.Root(Binding.Context, source, GraphKey, _nativeDomains);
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
        GraphKeyValue value,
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
                is GraphSourceKind.Edge
            && value is GraphSourceKey owner)
        {
            var parts = GraphRelationalCanonicalIdentity.ReadSimpleKey(owner);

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
        GraphSourceDescriptor source
    )
    {
        var root = GraphRelationalSourceQuery.Root(Binding.Context, source, GraphKey, _nativeDomains);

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
            Root);

        var scoped = GraphRelationalSourceQuery.Any(Root(parent), Expression.Lambda(match, owner));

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
}
