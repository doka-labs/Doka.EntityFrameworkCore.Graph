namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async IAsyncEnumerable<GraphRelationalMutationRow> ReadRootAsync(
        GraphSourceDescriptor source,
        IQueryable root,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null,
        bool chargeWork = false,
        int? maximumRows = null
    )
    {
        var table = Table(source);
        var properties = RootProperties(source, table, additionalProperties);
        var row = Expression.Parameter(root.ElementType, "protectedGraphRow");
        var projection = RootProjection(row, properties);

        object?[]? after = null;
        var ownsPosition = false;
        var returned = 0;

        try
        {
            while (true)
            {
                Validate(cancellationToken);
                var query = RootPage(source, root, table, after, row, projection);
                var capacity = maximumRows is { } maximum
                    ? Math.Min(128, maximum - returned)
                    : 128;

                if (chargeWork && Execution.RemainingTransitions is { } work)
                {
                    if (work == 0)
                    {
                        var more = await query
                            .AnyAsync(cancellationToken)
                            .ConfigureAwait(false);

                        Validate(cancellationToken);

                        if (more)
                        {
                            Execution.AcquireTransition();
                        }

                        yield break;
                    }

                    capacity = (int)Math.Min(capacity, work);
                }

                capacity = RetainedCapacity(capacity, properties.Count);

                using var page = await GraphRelationalRows<object?[]>
                    .ReadAsync(
                        query,
                        Execution,
                        capacity,
                        cancellationToken)
                    .ConfigureAwait(false);

                Validate(cancellationToken);

                if (page is null
                    || page.Count == 0)
                {
                    yield break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    Validate(cancellationToken);

                    if (chargeWork)
                    {
                        Execution.AcquireTransition();
                    }

                    var values = RootValues(properties, page[index]);

                    // WHY: EF has closed its native reader before this yield. Consumers may issue
                    // writes and canonical-key lookups on the same transaction without MARS.
                    var detached = new GraphRelationalMutationRow(source, values, Execution);

                    try
                    {
                        await _dialect
                            .ProtectReadRowAsync(Lease, detached, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        detached.Dispose();

                        throw;
                    }

                    yield return detached;
                    returned++;
                }

                if ((maximumRows is { } limit && returned >= limit)
                    || page.Count < page.Capacity)
                {
                    yield break;
                }

                if (!ownsPosition)
                {
                    Execution.Retain(1);
                    ownsPosition = true;
                }

                var previous = after;
                after = NextPosition(table, properties, page[^1]);

                if (previous is not null)
                {
                    Array.Clear(previous);
                }
            }
        }
        finally
        {
            if (after is not null)
            {
                Array.Clear(after);
            }

            if (ownsPosition)
            {
                Execution.Release(1);
            }
        }
    }

    // WHY: Seek positions carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    /// <summary>Orders and projects the next page after the exclusive seek position.</summary>
    private IQueryable<object?[]> RootPage(
        GraphSourceDescriptor source,
        IQueryable root,
        GraphRelationalMutationTable table,
        object?[]? after,
        ParameterExpression row,
        NewArrayExpression projection
    )
    {
        var selected = after is null
            ? root
            : ReadPlatform.SeekAfter(Binding.Context, root, source, table.Locator, after);

        selected = GraphRelationalSourceQuery.Ordered(selected, table.Locator);

        return GraphRelationalSourceQuery.Select<object?[]>(selected, Expression.Lambda(projection, row));
    }

    private int RetainedCapacity(
        int capacity,
        int fields
    )
    {
        if (Execution.RemainingRetainedRecords is { } remaining)
        {
            // WHY: The closed page and its next detached row overlap. Filling the whole
            // budget with transport rows would reject a stream that can advance in smaller pages.
            capacity = (int)Math.Min(capacity, Math.Max(0, remaining - fields - 3L));
        }

        return capacity;
    }

    private IReadOnlyList<IProperty> RootProperties(
        GraphSourceDescriptor source,
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty>? additionalProperties
    )
    {
        var properties = GraphRelationalMutationSelection.Snapshot(Binding.Descriptor, source.Metadata);

        if (additionalProperties is { Count: > 0 })
        {
            properties = properties
                .Concat(additionalProperties)
                .Distinct()
                .ToArray();
        }

        if (properties.Any(property => !table.Properties.Contains(property)))
        {
            throw Invariant("A snapshot field is outside this actual physical source's mapped columns.");
        }

        return properties;
    }

    private static NewArrayExpression RootProjection(
        ParameterExpression row,
        IReadOnlyList<IProperty> properties
    ) => Expression.NewArrayInit(
        typeof(object),
        properties.Select(property =>
            Expression.Convert(GraphRelationalProjection.Property(row, property), typeof(object))));

    // WHY: Snapshot values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static Dictionary<IProperty, object?> RootValues(
        IReadOnlyList<IProperty> properties,
        object?[] cells
    )
    {
        var values = new Dictionary<IProperty, object?>(properties.Count);

        for (var component = 0; component < properties.Count; component++)
        {
            values.Add(properties[component], cells[component]);
        }

        return values;
    }

    // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    /// <summary>Snapshots the locator of the last page row as the exclusive seek position of the next page.</summary>
    private static object?[] NextPosition(
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty> properties,
        object?[] last
    )
    {
        var after = new object?[table.Locator.Count];

        for (var component = 0; component < table.Locator.Count; component++)
        {
            var propertyIndex = IndexOf(properties, table.Locator[component]);
            after[component] = GraphRelationalProjection.Snapshot(
                table.Locator[component],
                last[propertyIndex]);
        }

        return after;
    }
}
