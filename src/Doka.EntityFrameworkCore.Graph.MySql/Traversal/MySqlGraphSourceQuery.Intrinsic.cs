namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Starts FromSql at the real typed or named DbSet before composing any query operators.</summary>
    internal static IQueryable SqlRoot(
        DbContext context,
        IEntityType metadata,
        string sql,
        object[] parameters
    ) => s_roots
        .GetValue(metadata, static entity => new RootFactory(entity))
        .CreateSql(context, sql, parameters);

    /// <summary>Escapes literal SQL text before separately constructed FromSql parameter slots are added.</summary>
    internal static string SqlRootLiteral(
        string text
    ) => text
        .Replace("{", "{{", StringComparison.Ordinal)
        .Replace("}", "}}", StringComparison.Ordinal);

    /// <summary>Renders only the intrinsic row presence selected by the shared physical mapping authority.</summary>
    internal static string? IntrinsicPresenceSqlRoot(
        MySqlGraphMutationTable table,
        string alias
    ) => IntrinsicPresenceCore(table, alias, indexed: true);

    /// <summary>Uses native SQL literals for the same qualified intrinsic row-presence condition.</summary>
    internal static string? IntrinsicPresenceSql(
        MySqlGraphMutationTable table,
        string alias
    ) => IntrinsicPresenceCore(table, alias, indexed: false);

    private static string? IntrinsicPresenceCore(
        MySqlGraphMutationTable table,
        string alias,
        bool indexed
    )
    {
        var condition = table.Presence;

        if (condition.Required.Count == 0
            && condition.AnyNonNull.Count == 0)
        {
            return null;
        }

        // WHY: FromSql's default mapping can erase actual optional-table nullability. Native
        // predicates retain EF's selected presence condition before that model simplification.
        var required = condition.Required.Count == 0
            ? null
            : string.Join(" AND ", condition.Required.Select(NotNull));

        var any = condition.AnyNonNull.Count == 0
            ? null
            : $$"""({{string.Join(" OR ", condition.AnyNonNull.Select(NotNull))}})""";

        return true switch
        {
            _ when required is null => any,
            _ when any is null => required,
            _ => $$"""({{required}}) AND {{any}}""",
        };

        string NotNull(
            IReadOnlyProperty property
        )
        {
            var column = table.Column((IProperty)property, alias);

            return $$"""
                {{
                    (indexed
                        ? SqlRootLiteral(column)
                        : column)
                }} IS NOT NULL
                """;
        }
    }
}
