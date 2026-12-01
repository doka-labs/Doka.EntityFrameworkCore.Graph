namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAddressQuery
{
    /// <summary>Restricts a frontier by the lexicographic pair of Current sequence and full physical key.</summary>
    internal IQueryable Frontier<TNodeKey>(
        IQueryable joined,
        MySqlGraphWorkset<TNodeKey> workset,
        GraphWorksetPortion<TNodeKey> portion,
        IEntityType currentMetadata
    )
        where TNodeKey : notnull
    {
        if (!_session.RuntimeFacts.IsMariaDb)
        {
            return BoundCurrentFrontier(joined, currentMetadata);
        }

        var parameters = new List<MySqlGraphParameter>(workset.ScopeParameters("seek_"));
        var sequenceMapping = _shape.Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping();
        parameters.Add(new MySqlGraphParameter("seek_first", sequenceMapping, portion.FirstSequence, false));
        parameters.Add(new MySqlGraphParameter("seek_last", sequenceMapping, portion.LastSequence, false));
        var nativeSequence = $$"""{{Quote("c")}}.{{Quote("Sequence")}}""";
        var sql = $$"""
            {{Select(nativeSequence)}} FROM {{workset.CurrentTable}} AS {{Quote("c")}} CROSS JOIN
             {{From(parameters)}} AS {{Quote("p")}} WHERE {{workset.ScopePredicate("c", "seek_")}} AND
             {{nativeSequence}} >= @seek_first AND {{nativeSequence}} <= @seek_last
            """;

        if (_after is not null)
        {
            parameters.Add(new MySqlGraphParameter("seek_sequence", sequenceMapping, _sequence, false));

            // WHY: A smaller locator at a later anchor is still after the previous (sequence, locator) pair.
            sql += $$"""
                 AND ({{nativeSequence}} > @seek_sequence OR ({{nativeSequence}} = @seek_sequence AND
                 ({{After(parameters)}})))
                """;
        }

        return MatchFrontier(joined, sql, parameters, currentMetadata);
    }

    /// <summary>Seeks a genuine result frontier by its owned sequence and the complete physical source key.</summary>
    internal IQueryable Frontier(
        IQueryable joined,
        string ownedCurrentSql,
        IReadOnlyList<MySqlGraphParameter> currentParameters,
        IEntityType currentMetadata
    )
    {
        if (!_session.RuntimeFacts.IsMariaDb)
        {
            return BoundCurrentFrontier(joined, currentMetadata);
        }

        var parameters = new List<MySqlGraphParameter>(currentParameters);
        var nativeSequence = $$"""{{Quote("c")}}.{{Quote("Sequence")}}""";
        var sql = $$"""
            {{Select(nativeSequence)}} FROM ({{ownedCurrentSql}}) AS {{Quote("c")}} CROSS JOIN
             {{From(parameters)}} AS {{Quote("p")}}
            """;

        if (_after is not null)
        {
            parameters.Add(
                new MySqlGraphParameter(
                    "seek_sequence",
                    _shape.Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                    _sequence,
                    false));

            sql += $$"""
                 WHERE ({{nativeSequence}} > @seek_sequence OR ({{nativeSequence}} = @seek_sequence AND
                 ({{After(parameters)}})))
                """;
        }

        return MatchFrontier(joined, sql, parameters, currentMetadata);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Seeks through the already bound Current row without reopening its native temporary table.</summary>
    private IQueryable BoundCurrentFrontier(
        IQueryable joined,
        IEntityType currentMetadata
    )
    {
        var row = Expression.Parameter(joined.ElementType, "joined");
        var original = Expression.Property(row, "Original");
        var address = Expression.Parameter(typeof(Dictionary<string, object>), "address");
        List<MySqlGraphParameter> parameters = [];
        var physical = Root($$"""{{Select("0")}} FROM {{From(parameters)}} AS {{Quote("p")}}""", parameters);
        var predicate = MySqlGraphSourceQuery.Any(
            physical,
            Expression.Lambda(Match(original, address), address));

        if (_after is not null)
        {
            var current = Expression.Property(row, "Current");
            var sequence = MySqlGraphProjection.Property(current, currentMetadata.FindProperty("Sequence")!);
            var previous = MySqlGraphProjection.Parameter(_sequence, typeof(long));
            var after = Expression.OrElse(
                Expression.GreaterThan(sequence, previous),
                Expression.AndAlso(Expression.Equal(sequence, previous), After(original)));

            predicate = Expression.AndAlso(predicate, after);
        }

        // WHY: MySQL cannot reopen a TEMPORARY table in one statement. The ordinary join already
        // owns Current and its scope/portion constraints; reuse that row for sequence ordering.
        // Keep the original physical membership witness and mapped native locator comparisons.
        return MySqlGraphSourceQuery.Where(joined, Expression.Lambda(predicate, row));
    }

    /// <summary>Uses the existing provider-translated comparison marker on the qualified physical locator.</summary>
    private Expression After(
        Expression original
    )
    {
        Expression result = Expression.Constant(false);
        Expression prefix = Expression.Constant(true);

        for (var index = 0; index < _shape.Properties.Count; index++)
        {
            var property = _shape.Properties[index];
            var column = MySqlGraphProjection.Property(original, property);
            var value = MySqlGraphProjection.Parameter(_after![index], property.ClrType);
            var greater = Expression.Call(s_nativeGreaterThan.MakeGenericMethod(property.ClrType), column, value);
            result = Expression.OrElse(result, Expression.AndAlso(prefix, greater));
            prefix = Expression.AndAlso(prefix, MySqlGraphProjection.Equal(column, value));
        }

        return result;
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable MatchFrontier(
        IQueryable joined,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        IEntityType currentMetadata
    )
    {
        var row = Expression.Parameter(joined.ElementType, "joined");
        var original = Expression.Property(row, "Original");
        var current = Expression.Property(row, "Current");
        var address = Expression.Parameter(typeof(Dictionary<string, object>), "address");
        var sequence = MySqlGraphProjection.Property(current, currentMetadata.FindProperty("Sequence")!);
        var match = Expression.AndAlso(
            Expression.Equal(
                sequence,
                MySqlGraphProjection.Property(address, _shape.Metadata.FindProperty("Sequence")!)),
            Match(original, address));

        var root = Root(sql, parameters);

        return MySqlGraphSourceQuery.Where(
            joined,
            Expression.Lambda(MySqlGraphSourceQuery.Any(root, Expression.Lambda(match, address)), row));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Retains one copied position only after the complete candidate batch has been validated.</summary>
    internal void MoveAfter(
        long sequence,
        ReadOnlySpan<object?> locator
    )
    {
        _session.Execution.Retain(1);
        object?[] position;

        try
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            position = locator.ToArray();
        }
        catch
        {
            _session.Execution.Release(1);

            throw;
        }

        Dispose();
        _after = position;
        _sequence = sequence;
    }

    private string After(
        List<MySqlGraphParameter> parameters
    )
    {
        var sql = new StringBuilder();

        for (var index = 0; index < _shape.Properties.Count; index++)
        {
            var name = "seek_l" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    _shape
                        .Properties[index]
                        .GetRelationalTypeMapping(),
                    _after![index],
                    false));

            if (index != 0)
            {
                sql.Append(" OR ");
            }

            sql.Append('(');

            for (var prefix = 0; prefix < index; prefix++)
            {
                sql
                    .Append(Column(prefix))
                    .Append(" = @seek_l")
                    .Append(prefix.ToString(CultureInfo.InvariantCulture))
                    .Append(" AND ");
            }

            sql
                .Append(Column(index))
                .Append(" > @")
                .Append(name)
                .Append(')');
        }

        return sql.ToString();
    }
}
