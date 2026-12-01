namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal sealed partial class GraphRelationalDbMutationStore
{
    internal override IAsyncEnumerable<GraphRelationalMutationRow> ReadRowsAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor? key,
        GraphKeyValue? keyValue,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken,
        int? maximumRows = null
    ) => ReadRowsCoreAsync(
        source,
        key,
        keyValue,
        predicates,
        chargeWork: false,
        maximumRows: maximumRows,
        cancellationToken: cancellationToken);

    internal override IAsyncEnumerable<GraphRelationalMutationRow> ReadScanRowsAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken
    ) => ReadRowsCoreAsync(
        source,
        null,
        null,
        predicates,
        chargeWork: true,
        maximumRows: null,
        cancellationToken: cancellationToken);

    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadRowsCoreAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor? key,
        GraphKeyValue? keyValue,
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

        var root = Root(source);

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
