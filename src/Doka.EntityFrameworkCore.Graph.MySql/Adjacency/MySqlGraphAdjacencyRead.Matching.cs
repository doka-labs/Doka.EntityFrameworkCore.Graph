namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyRead
{
    private Expression MatchOriginal(
        IEntityType ownerType,
        Expression owner,
        GraphAdjacencyOriginalDescriptor decoder,
        Expression original
    )
    {
        if (!_tables.TryGetValue(GraphAdjacencyTableRole.CompactOriginal, out var mapType))
        {
            return Witness(ownerType, owner, decoder, original);
        }

        var map = Expression.Parameter(mapType.ClrType, "adjacencyOriginal");
        var match = MySqlGraphProjection.Equal(
            Property(mapType, map, "Original"),
            Property(ownerType, owner, "Original"));

        if (_session.Descriptor.IsMultigraph)
        {
            match = Expression.AndAlso(match, MatchNamed(mapType, map, ownerType, owner));
        }

        match = Expression.AndAlso(match, Witness(mapType, map, decoder, original));

        return MySqlGraphSourceQuery.Any(Root(mapType), Expression.Lambda(match, map));
    }

    private static Expression Witness(
        IEntityType ownerType,
        Expression owner,
        GraphAdjacencyOriginalDescriptor decoder,
        Expression original
    )
    {
        Expression match = Expression.Constant(true);

        if (ownerType.FindProperty("Source") is { } source)
        {
            match = MySqlGraphProjection.Equal(
                MySqlGraphProjection.Property(owner, source),
                MySqlGraphProjection.Parameter(decoder.Slot, source.ClrType));
        }

        for (var index = 0; index < decoder.WitnessTuple.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(ownerType, owner, decoder.WitnessTuple[index].Name),
                    MySqlGraphProjection.Property(original, decoder.ScopedPrincipalTuple[index])));
        }

        return match;
    }

    private static Expression MatchNamed(
        IEntityType firstType,
        Expression first,
        IEntityType secondType,
        Expression second
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0;
            firstType.FindProperty("L" + index.ToString(CultureInfo.InvariantCulture)) is not null;
            index++)
        {
            var name = "L" + index.ToString(CultureInfo.InvariantCulture);
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(firstType, first, name),
                    Property(secondType, second, name)));
        }

        if (firstType.FindProperty("Kind") is not null
            && secondType.FindProperty("Kind") is not null)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(firstType, first, "Kind"),
                    Property(secondType, second, "Kind")));
        }

        return match;
    }

    private static Expression Components(
        IEntityType metadata,
        Expression row,
        string prefix,
        IReadOnlyList<Expression> values
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < values.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(metadata, row, prefix + index.ToString(CultureInfo.InvariantCulture)),
                    values[index]));
        }

        return match;
    }

    private IQueryable Root(
        IEntityType metadata,
        bool includeGeneration = true,
        bool originalLookup = false
    )
    {
        var row = Expression.Parameter(metadata.ClrType, "adjacencyScope");
        var singleton = metadata.FindProperty("ScopeSlot");
        var match = ScopeMatch(metadata, row, singleton, includeGeneration);
        var originalIndex = originalLookup
            ? _originalArcIndex
            : null;

        var frame = _session.MutationOwner;
        var root = frame is not null || originalIndex is not null
            ? NativeRoot(metadata, singleton, includeGeneration, originalIndex, frame)
            : MySqlGraphSourceQuery.Root(_session.Context, metadata);

        return MySqlGraphSourceQuery.Where(root, Expression.Lambda(match, row));
    }

    private Expression ScopeMatch(
        IEntityType metadata,
        ParameterExpression row,
        IProperty? singleton,
        bool includeGeneration
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < _scope.Length; index++)
        {
            var property = singleton
                ?? metadata.FindProperty("S" + index.ToString(CultureInfo.InvariantCulture))
                ?? throw Invalid("The complete adjacency scope column is absent.");

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    MySqlGraphProjection.Parameter(_scope[index], property.ClrType)));
        }

        if (includeGeneration)
        {
            var property = metadata.FindProperty("Generation")!;
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    MySqlGraphProjection.Parameter(_generation, property.ClrType)));
        }

        return match;
    }

    /// <summary>Reads the current scope rows through explicit SQL with the selected index and lock.</summary>
    private IQueryable NativeRoot(
        IEntityType metadata,
        IProperty? singleton,
        bool includeGeneration,
        string? originalIndex,
        MySqlGraphMutationScope? frame
    )
    {
        frame?.Validate(_session.Execution.CancellationToken);
        var store = StoreObjectIdentifier.Create(metadata, StoreObjectType.Table)
            ?? throw Invalid("An owned current adjacency root requires its actual physical table.");

        var helper = _session.Context.GetService<ISqlGenerationHelper>();
        List<MySqlGraphParameter> parameters = [];
        List<string> predicates = [];

        for (var index = 0; index < _scope.Length; index++)
        {
            var property = singleton ?? metadata.FindProperty("S" + index.ToString(CultureInfo.InvariantCulture))!;
            var name = "scope" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    property.GetRelationalTypeMapping(),
                    _scope[index],
                    false));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        if (includeGeneration)
        {
            var property = metadata.FindProperty("Generation")!;
            parameters.Add(
                new MySqlGraphParameter(
                    "generation",
                    property.GetRelationalTypeMapping(),
                    _generation,
                    false));

            predicates.Add(
                $$"""
                {{
                    helper.DelimitIdentifier(property.GetColumnName(store)!)
                }} = @generation
                """);
        }

        var columns = metadata
            .GetProperties()
            .Select(property =>
                helper.DelimitIdentifier(property.GetColumnName(store)!));

        var columnSql = string.Join(", ", columns);
        var identifierSql = helper.DelimitIdentifier(store.Name, store.Schema);
        var indexHintSql = MySqlGraphWriterSourceQuery.IndexHintSql(
            originalIndex is null
                ? null
                : helper.DelimitIdentifier(originalIndex),
            forceIndex: true);

        var predicateSql = string.Join(" AND ", predicates);
        var conditionSql = frame is null
            ? string.Empty
            : " LOCK IN SHARE MODE";

        var sql = $$"""
            SELECT {{columnSql}} FROM {{identifierSql}}{{indexHintSql}} WHERE
             {{predicateSql}}{{conditionSql}}
            """;

        return MySqlGraphSourceQuery.SqlRoot(
            _session.Context,
            metadata,
            sql,
            MySqlGraphSourceQuery.NativeParameters(_session, parameters));
    }
}
