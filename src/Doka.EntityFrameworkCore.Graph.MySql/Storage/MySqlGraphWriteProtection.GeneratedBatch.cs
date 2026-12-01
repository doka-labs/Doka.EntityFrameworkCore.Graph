namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Resolves complete generated originals with explicit native locator/ordinal attribution.</summary>
    internal async IAsyncEnumerable<(long Ordinal, ProtectedRow Row)> ReadGeneratedBatchAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphGeneratedLocator> locators,
        Action<IDisposable> own,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Validate();
        var root = MySqlGraphWriterSourceQuery.BindScope(this, source, MySqlGraphWriterLock.Share);
        own(root);
        var query = await root
            .PrepareCurrentQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        var projected = GeneratedProjection(query, root, locators);

        using var page = await MySqlGraphRows<object?[]>
            .ReadAsync(
                projected,
                Frame.Execution,
                locators.Count + 1,
                Frame.Lease,
                cancellationToken)
            .ConfigureAwait(false);

        Validate();

        if (page is not null
            && page.Capacity < locators.Count + 1)
        {
            throw Frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        if (page is null
            || page.Count != locators.Count)
        {
            throw Invariant("Bundled generated readback requires one actual original per native receipt.");
        }

        var seen = new HashSet<long>();
        var reserved = 0L;
        Frame.Execution.Retain(1);

        try
        {
            for (var index = 0; index < page.Count; index++)
            {
                var ordinal = (long)page[index][0]!;
                var selected = AttributedInput(locators, ordinal, seen);

                Frame.Execution.Retain(1);
                reserved++;
                Frame.Execution.Retain(1);
                var snapshot = new object?[root.Properties.Count];
                ProtectedRow original;

                try
                {
                    for (var field = 0; field < snapshot.Length; field++)
                    {
                        snapshot[field] = root
                            .Properties[field]
                            .GetKeyValueComparer()
                            .Snapshot(
                                page[index][field + 1]);
                    }

                    original = new ProtectedRow(source, root, snapshot, Frame.Execution, null, ownsRoot: false);
                    _rows.Add(original);
                }
                catch
                {
                    Frame.Execution.Release(1);

                    throw;
                }

                RecordGeneratedAddress(source, original, locators[selected]);

                yield return (ordinal, original);
            }
        }
        finally
        {
            Frame.Execution.Release(reserved + 1L);
        }
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Selects each attributed original with its native receipt ordinal and every mapped column.</summary>
    private static IQueryable<object?[]> GeneratedProjection(
        IQueryable query,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        IReadOnlyList<GraphGeneratedLocator> locators
    )
    {
        var row = Expression.Parameter(query.ElementType, "generatedBatchOriginal");
        var attribution = GraphGeneratedLocator.Predicate(row, locators);
        query = MySqlGraphSourceQuery.Where(query, Expression.Lambda(attribution.Match, row));
        var cells = new Expression[root.Properties.Count + 1];
        cells[0] = Expression.Convert(attribution.Ordinal, typeof(object));

        for (var index = 0; index < root.Properties.Count; index++)
        {
            var property = root.Properties[index];
            cells[index + 1] = Expression.Convert(
                MySqlGraphBinaryProjection.Wrap(
                    MySqlGraphProjection.Property(row, property),
                    property.GetRelationalTypeMapping()),
                typeof(object));
        }

        return MySqlGraphSourceQuery
            .Select<object?[]>(
                query,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), cells), row))
            .TagWith("doka-graph-generated-batch");
    }

    private static int AttributedInput(
        IReadOnlyList<GraphGeneratedLocator> locators,
        long ordinal,
        HashSet<long> seen
    )
    {
        var selected = -1;

        for (var input = 0; input < locators.Count; input++)
        {
            if (locators[input].Ordinal == ordinal)
            {
                selected = input;

                break;
            }
        }

        if (selected < 0
            || !seen.Add(ordinal))
        {
            throw Invariant("Bundled output has missing or duplicate native input attribution.");
        }

        return selected;
    }

    private void RecordGeneratedAddress(
        GraphSourceDescriptor source,
        ProtectedRow original,
        GraphGeneratedLocator locator
    )
    {
        var table = SourceWitnesses.ModelTable(source.Metadata);
        Frame.Execution.Retain(1);
        _hostAddressReservations++;
        (_hostOriginalAddresses ??=
            new Dictionary<object?[], OriginalAddress>(ReferenceEqualityComparer.Instance)).Add(
            original.Values,
            new OriginalAddress(table, locator.Values, null, null));
    }
}
