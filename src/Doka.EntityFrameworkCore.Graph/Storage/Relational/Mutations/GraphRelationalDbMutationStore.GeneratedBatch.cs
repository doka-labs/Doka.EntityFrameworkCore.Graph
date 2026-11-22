namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override bool SupportsBundledGeneratedReadback => true;

    /// <inheritdoc />
    internal override async IAsyncEnumerable<GraphGeneratedOriginal> ReadGeneratedBatchAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphGeneratedLocator> locators,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(source);
        RequireProtection();
        await EnsureNativeDomainsAsync(source, cancellationToken)
            .ConfigureAwait(false);

        var properties = GraphRelationalMutationSelection.Snapshot(Binding.Descriptor, source.Metadata);
        var root = Root(source, GraphKey);
        var row = Expression.Parameter(root.ElementType, "generatedBatchOriginal");
        var attribution = GraphGeneratedLocator.Predicate(row, locators);
        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(attribution.Match, row));
        var cells = new Expression[properties.Count + 1];
        cells[0] = Expression.Convert(attribution.Ordinal, typeof(object));

        for (var index = 0; index < properties.Count; index++)
        {
            cells[index + 1] = Expression.Convert(
                GraphRelationalProjection.Property(row, properties[index]),
                typeof(object));
        }

        var query = GraphRelationalSourceQuery
            .Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), cells), row))
            .TagWith("doka-graph-generated-batch");

        // WHY: One extra row proves multiplicity instead of trusting result order or silently truncating
        // an ambiguous native locator. The complete reader closes before a caller maintains derived state.
        using var page = await GraphRelationalRows<object?[]>
            .ReadAsync(
                query,
                Execution,
                locators.Count + 1,
                cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        if (page is not null
            && page.Capacity < locators.Count + 1)
        {
            throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        if (page is null
            || page.Count != locators.Count)
        {
            throw Invariant("Bundled generated readback requires one actual physical original per receipt.");
        }

        var seen = new HashSet<long>();
        var reserved = 0L;
        Execution.Retain(1);

        try
        {
            for (var index = 0; index < page.Count; index++)
            {
                var ordinal = (long)page[index][0]!;

                if (locators.All(locator => !(locator.Ordinal == ordinal))
                    || !seen.Add(ordinal))
                {
                    throw Invariant("Bundled native output has absent or duplicate input attribution.");
                }

                Execution.Retain(1);
                reserved++;
                var values = new Dictionary<IProperty, object?>(properties.Count);

                for (var field = 0; field < properties.Count; field++)
                {
                    values.Add(properties[field], page[index][field + 1]);
                }

                var original = new GraphRelationalMutationRow(source, values, Execution);

                try
                {
                    await _dialect
                        .ProtectReadRowAsync(Lease, original, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    original.Dispose();

                    throw;
                }

                yield return new GraphGeneratedOriginal(ordinal, original);
            }
        }
        finally
        {
            Execution.Release(reserved + 1L);
        }
    }
}
