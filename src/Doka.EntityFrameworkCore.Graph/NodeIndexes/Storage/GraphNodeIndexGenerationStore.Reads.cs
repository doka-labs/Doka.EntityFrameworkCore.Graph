namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphNodeIndexGenerationStore<TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Resolves a complete active generation owned by this exact graph and named index.</summary>
    internal async ValueTask<GraphNodeIndexStoredGeneration?> ReadActiveAsync(
        CancellationToken cancellationToken
    )
    {
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        var header = await Headers()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (header?["ActiveGeneration"] is not Guid generation)
        {
            return null;
        }

        var row = await Generations(generation)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("The index owner points to a missing generation.");

        Validate(cancellationToken);

        return new GraphNodeIndexStoredGeneration(generation, (long?)row["Root"], (long)row["Count"]);
    }

    /// <summary>Rejects an explicitly retired generation before a borrowed reader can return empty success.</summary>
    internal async Task RequireGenerationAsync(
        Guid generation,
        CancellationToken cancellationToken
    )
    {
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await Generations(generation)
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw Invalid("The captured index generation has been retired.");
        }

        Validate(cancellationToken);
    }

    /// <summary>Reads a single tree node through its generation/ordinal primary key.</summary>
    internal async ValueTask<GraphNodeIndexStoredNode<TNodeKey>?> ReadNodeAsync(
        Guid generation,
        long ordinal,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        var row = await QueryNodes(generation)
            .SingleOrDefaultAsync(value => EF.Property<long>(value, "Ordinal") == ordinal, cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        return row is null
            ? null
            : CaptureNode(row);
    }

    /// <summary>Reads a bounded ordinal interval without eagerly decoding unvisited tree nodes.</summary>
    internal async Task ReadWindowAsync(
        Guid generation,
        long start,
        long end,
        Dictionary<string, object>?[] destination,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var query = QueryNodes(generation)
            .Where(row => EF.Property<long>(row, "Ordinal") >= start && EF.Property<long>(row, "Ordinal") <= end);

        var rows = GraphNodeIndexReadOperation.ReadInSessionAsync(
            _session,
            _session.Execution,
            _ => query.AsAsyncEnumerable(),
            static row => row,
            cancellationToken);

        // WHY: The native cursor and each demand share the operation token without linking.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in rows
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            destination[checked((int)((long)row["Ordinal"] - start))] = row;
        }

        Validate(cancellationToken);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Creates a detached native query without loading an entire persistent index.</summary>
    internal IQueryable<Dictionary<string, object>> QueryNodes(
        Guid generation
    )
    {
        if (!_readQualified)
        {
            throw Invalid("The node-index read population must be qualified before opening a query.");
        }

        return Scoped(_nodes)
            .Where(row => EF.Property<Guid>(row, "Generation") == generation);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Orders mapped sort scalars natively, followed by the generation's deterministic node ordinal.</summary>
    internal IQueryable<Dictionary<string, object>> QueryOrdered(
        Guid generation,
        bool reverse
    )
    {
        IQueryable source = QueryNodes(generation);
        var first = true;

        // WHY: Apply null placement and mapped value order independently for each composite coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < _tables.SortColumns.Count; component++)
        {
            var property = Property(_nodes, _tables.SortColumns[component]);
            var row = Expression.Parameter(typeof(Dictionary<string, object>), "indexNode");
            var value = GraphRelationalProjection.Property(row, property);

            if (property.IsNullable)
            {
                var isNull = Expression.Equal(value, Expression.Constant(null, value.Type));
                var nullsFirst = _index.NullOrder is GraphNodeIndexNullOrder.First;
                source = Order(source, row, isNull, nullsFirst != reverse, first);
                first = false;
            }

            source = Order(source, row, value, _index.Descending != reverse, first);
            first = false;
        }

        var ordinalRow = Expression.Parameter(typeof(Dictionary<string, object>), "indexOrdinal");
        source = Order(
            source,
            ordinalRow,
            GraphRelationalProjection.Property(ordinalRow, Property(_nodes, "Ordinal")),
            reverse,
            first);

        return (IQueryable<Dictionary<string, object>>)source;
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Streams an inclusive box in the builder-qualified complete node order.</summary>
    internal IQueryable<Dictionary<string, object>> QueryRange(
        Guid generation,
        double[] lower,
        double[] upper
    )
    {
        var source = QueryNodes(generation);
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "spatialNode");
        Expression predicate = Expression.Constant(true);

        // WHY: Scalar axis predicates stay in SQL; no generation-sized CLR result is required for node ordering.
        for (var axis = 0; axis < lower.Length; axis++)
        {
            var value = GraphRelationalProjection.Property(
                row,
                Property(_nodes, "A" + axis.ToString(CultureInfo.InvariantCulture)));

            predicate = Expression.AndAlso(
                predicate,
                Expression.AndAlso(
                    Expression.GreaterThanOrEqual(
                        value,
                        GraphRelationalProjection.Parameter(lower[axis], typeof(double))),
                    Expression.LessThanOrEqual(
                        value,
                        GraphRelationalProjection.Parameter(upper[axis], typeof(double)))));
        }

        IQueryable ordered = source.Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row));

        // WHY: The builder records qualified complete node order independently of SQL collation or tree layout.
        ordered = Order(
            ordered,
            row,
            GraphRelationalProjection.Property(row, Property(_nodes, "NodeRank")),
            descending: false,
            first: true);

        return (IQueryable<Dictionary<string, object>>)ordered;
    }

    private static IQueryable Order(
        IQueryable source,
        ParameterExpression row,
        Expression value,
        bool descending,
        bool first
    ) => source.Provider.CreateQuery(
        Expression.Call(
            typeof(Queryable),
            (first, descending) switch
            {
                (true, true) => nameof(Queryable.OrderByDescending),
                (true, false) => nameof(Queryable.OrderBy),
                (false, true) => nameof(Queryable.ThenByDescending),
                (false, false) => nameof(Queryable.ThenBy),
            },
            [source.ElementType, value.Type],
            source.Expression,
            Expression.Quote(Expression.Lambda(value, row))));

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> Headers() => Scoped(_header)
        .Where(row => EF.Property<int>(row, "IndexSlot") == 0);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> Generations(
        Guid generation
    ) => Scoped(_generations)
        .Where(row => EF.Property<Guid>(row, "Generation") == generation);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> Scoped(
        GraphRelationalMutationTable table
    )
    {
        // WHY: Private rows have their own complete graph predicate, independent of Host query filters/tracking.
        var source = _binding
            .Context
            .Set<Dictionary<string, object>>(table.Metadata.Name)
            .AsNoTracking()
            .IgnoreQueryFilters();

        if (_graphValues.Length is 0)
        {
            return source;
        }

        var row = Expression.Parameter(typeof(Dictionary<string, object>), "indexOwner");
        Expression predicate = Expression.Constant(true);

        // WHY: Equality is translated over actual mapped scalar types so native converters/collations remain active.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < _graphValues.Length; component++)
        {
            var property = Property(table, _tables.GraphColumns[component]);
            var value = GraphRelationalProjection.Property(row, property);
            var constant = GraphRelationalProjection.Parameter(_graphValues[component], value.Type);
            predicate = Expression.AndAlso(predicate, Expression.Equal(value, constant));
        }

        return source.Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row));
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal GraphNodeIndexStoredNode<TNodeKey> CaptureNode(
        Dictionary<string, object> row
    )
    {
        var sourceOrdinal = (int)row["SourceOrdinal"];

        if ((uint)sourceOrdinal >= (uint)_sources.Length)
        {
            throw Invalid("A stored node has an unknown source ordinal.");
        }

        var components = new object?[_tables.NodeKeyColumns.Count];

        // WHY: Reconstruct the typed key through its sole qualified canonical constructor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < components.Length; component++)
        {
            components[component] = row[_tables.NodeKeyColumns[component]];
        }

        var key = GraphRelationalProjection.Compose<TNodeKey>(
            _sources[sourceOrdinal].Key ?? throw Invalid("An index source has no complete canonical key."),
            components);

        var coordinates = new double[_index.Dimensions];

        // WHY: Read only the declared finite axes; there is no serialized payload to deserialize.
        for (var axis = 0; axis < coordinates.Length; axis++)
        {
            coordinates[axis] = (double)row["A" + axis.ToString(CultureInfo.InvariantCulture)];
        }

        var sort = new object?[_tables.SortColumns.Count];

        // WHY: Snapshot mutable mapped sort values before releasing the native row cursor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < sort.Length; component++)
        {
            var property = Property(_nodes, _tables.SortColumns[component]);
            sort[component] = GraphRelationalProjection.Snapshot(property, row[property.Name]);
        }

        return new GraphNodeIndexStoredNode<TNodeKey>(
            (long)row["Ordinal"],
            key,
            sourceOrdinal,
            (long?)row["Left"],
            (long?)row["Right"],
            (int)row["SplitAxis"],
            (double)row["SplitValue"],
            coordinates,
            sort,
            (long)row["NodeRank"],
            (long)row["MinimumNodeRank"]);
    }
}
