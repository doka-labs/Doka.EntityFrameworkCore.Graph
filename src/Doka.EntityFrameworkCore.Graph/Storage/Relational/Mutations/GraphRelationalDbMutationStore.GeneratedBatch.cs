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
        var query = GeneratedQuery(source, locators, properties);

        // WHY: One extra row proves multiplicity instead of trusting result order or silently truncating
        // an ambiguous native locator. The complete reader closes before a caller maintains derived state.
        using var read = await GraphRelationalRows<object?[]>
            .ReadAsync(
                query,
                Execution,
                locators.Count + 1,
                cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        var page = GeneratedPage(read, locators.Count);

        var seen = new HashSet<long>();
        var reserved = 0L;
        Execution.Retain(1);

        try
        {
            for (var index = 0; index < page.Count; index++)
            {
                var ordinal = (long)page[index][0]!;

                if (locators.All(locator => locator.Ordinal != ordinal)
                    || !seen.Add(ordinal))
                {
                    throw Invariant("Bundled native output has absent or duplicate input attribution.");
                }

                Execution.Retain(1);
                reserved++;
                var original = new GraphRelationalMutationRow(
                    source,
                    GeneratedValues(properties, page[index]),
                    Execution);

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

    /// <summary>Selects the attributed originals of every generated locator with their input ordinal.</summary>
    private IQueryable<object?[]> GeneratedQuery(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphGeneratedLocator> locators,
        IReadOnlyList<IProperty> properties
    )
    {
        var root = Root(source);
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

        return GraphRelationalSourceQuery
            .Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), cells), row))
            .TagWith("doka-graph-generated-batch");
    }

    private GraphRelationalRows<object?[]> GeneratedPage(
        GraphRelationalRows<object?[]>? page,

        // WHY: The receipt count is the exact page size that the bundled readback must return.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int count
    )
    {
        if (page is not null
            && page.Capacity < count + 1)
        {
            throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        if (page is null
            || page.Count != count)
        {
            throw Invariant("Bundled generated readback requires one actual physical original per receipt.");
        }

        return page;
    }

    // WHY: Row cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static Dictionary<IProperty, object?> GeneratedValues(
        IReadOnlyList<IProperty> properties,
        object?[] row
    )
    {
        var values = new Dictionary<IProperty, object?>(properties.Count);

        for (var field = 0; field < properties.Count; field++)
        {
            values.Add(properties[field], row[field + 1]);
        }

        return values;
    }
}
