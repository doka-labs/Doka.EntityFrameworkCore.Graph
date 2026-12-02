namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Advances complete physical locators using the database's own coordinate ordering.</summary>
internal static class GraphRelationalSeek
{
    private static readonly MethodInfo s_createMethod = typeof(GraphRelationalSeek)
        .GetMethod(nameof(Create), BindingFlags.Static | BindingFlags.NonPublic)!;

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Intersects the existing scoped population with a parameterized native key range.</summary>
    internal static IQueryable After(
        IQueryable root,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> last,
        DbContext context
    )
    {
        if (locator.Count == 0
            || locator.Count != last.Count
            || source.Metadata.ClrType != root.ElementType)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native seek requires the complete physical locator of this mapped population.");
        }

        var tableName = source.Metadata.GetTableName()
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "A native seek requires a mapped physical table.");

        var table = StoreObjectIdentifier.Table(tableName, source.Metadata.GetSchema());
        var sql = context.GetService<ISqlGenerationHelper>();
        var parameters = new object[locator.Count];
        using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var predicate = SeekPredicate(sql, table, locator, last, command, parameters);

        var text = $$"""
            SELECT * FROM {{sql.DelimitIdentifier(tableName, source.Metadata.GetSchema())}}
            WHERE {{predicate}}
            """;

        try
        {
            var seek = (IQueryable)s_createMethod
                .MakeGenericMethod(root.ElementType)
                .Invoke(
                    null,
                    [context, source.Metadata, text, parameters])!;

            return ScopeToSeek(root, seek, locator);
        }
        catch (TargetInvocationException error) when (error.InnerException is { } primary)
        {
            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Renders the lexicographic native key range and binds every value through its mapped codec.</summary>
    private static StringBuilder SeekPredicate(
        ISqlGenerationHelper sql,
        StoreObjectIdentifier table,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> last,
        DbCommand command,
        object[] parameters
    )
    {
        var predicate = new StringBuilder();

        // WHY: CLR operators cannot reproduce native GUID, binary or collated text ordering.
        // Keep every comparison on the mapped column and bind values through its actual codec.
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];
            var parameter = "dg_seek_" + index.ToString(CultureInfo.InvariantCulture);
            parameters[index] = property
                .GetRelationalTypeMapping()
                .CreateParameter(command, parameter, last[index]);

            if (index > 0)
            {
                predicate.Append(" OR ");
            }

            predicate.Append('(');

            for (var prefix = 0; prefix < index; prefix++)
            {
                predicate
                    .Append(
                        sql.DelimitIdentifier(
                            locator[prefix]
                                .GetColumnName(table)
                            ?? throw MissingColumn()))
                    .Append(" = ")
                    .Append(
                        sql.GenerateParameterName(
                            "dg_seek_"
                            + prefix.ToString(CultureInfo.InvariantCulture)))
                    .Append(" AND ");
            }

            predicate
                .Append(sql.DelimitIdentifier(property.GetColumnName(table) ?? throw MissingColumn()))
                .Append(" > ")
                .Append(sql.GenerateParameterName(parameter))
                .Append(')');
        }

        return predicate;
    }

    private static IQueryable ScopeToSeek(
        IQueryable root,
        IQueryable seek,
        IReadOnlyList<IProperty> locator
    )
    {
        var row = Expression.Parameter(root.ElementType, "seekOuter");
        var candidate = Expression.Parameter(root.ElementType, "seekCandidate");
        Expression equal = Expression.Constant(true);

        // WHY: Compose seek-candidate equality by physical locator index in its existing expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            equal = Expression.AndAlso(
                equal,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(row, locator[index]),
                    GraphRelationalProjection.Property(candidate, locator[index])));
        }

        return GraphRelationalSourceQuery.Where(
            root,
            Expression.Lambda(
                GraphRelationalSourceQuery.Any(seek, Expression.Lambda(equal, candidate)),
                row));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Uses the genuine mapped DbSet so native SQL remains in EF's translation pipeline.</summary>
    [UsedImplicitly]
    private static IQueryable Create<TEntity>(
        DbContext context,
        IEntityType entity,
        string sql,
        object[] parameters
    )
        where TEntity : class => (entity.HasSharedClrType
            ? context.Set<TEntity>(entity.Name)
            : context.Set<TEntity>())
        .FromSqlRaw(sql, parameters)
        .AsNoTracking()
        .IgnoreQueryFilters();

    private static GraphQueryException MissingColumn() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "A physical seek coordinate is not mapped to the selected table.");
}
