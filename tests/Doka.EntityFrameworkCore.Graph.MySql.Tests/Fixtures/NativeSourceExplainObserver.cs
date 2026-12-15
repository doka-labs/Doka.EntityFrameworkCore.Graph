namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Supplies native MySQL JSON/error domains and the existing traversal classifier.</summary>
internal static class NativeSourceExplainObserver
{
    /// <summary>Creates one shared exact-command capture owner for the selected native source shapes.</summary>
    internal static GraphSourceExplainObserver Create(
        Func<DbCommand, string?>? shape = null
    ) => new(
        "EXPLAIN FORMAT=JSON ",
        JsonValueKind.Object,
        shape ?? Shape,
        static parameter => (parameter as MySqlParameter)?.MySqlDbType.ToString(),
        static failure => (failure as MySqlException)?.Number,

        // WHY: MariaDB accepts EXPLAIN only behind the statement settings, not in front of them.
        GraphStatementText.WithoutSortSetting);

    private static string? Shape(
        DbCommand command
    )
    {
        var sql = GraphStatementText
            .WithoutSortSetting(command.CommandText)
            .TrimStart();

        if (sql.StartsWith("WITH RECURSIVE ", StringComparison.OrdinalIgnoreCase))
        {
            return "recursive";
        }

        if (!sql.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var edges = sql.Contains("`NativeEdges`", StringComparison.Ordinal)
            || sql.Contains("`CompositeEdges`", StringComparison.Ordinal);

        var frontier = sql.Contains("`Sequence`", StringComparison.Ordinal)
            && (sql.Contains("`doka_g_", StringComparison.Ordinal)
                || sql.Contains("`NativeWork", StringComparison.Ordinal));

        if (frontier && !edges)
        {
            for (var index = 0; index < command.Parameters.Count; index++)
            {
                if (command.Parameters[index].Value is long and > 128)
                {
                    return "frontier-continued";
                }
            }

            return "frontier-first";
        }

        if (edges)
        {
            return frontier
                ? "frontier-edges"
                : "original-edges";
        }

        return sql.Contains("`NativeNodes`", StringComparison.Ordinal)
            || sql.Contains("`CompositeNodes`", StringComparison.Ordinal)
                ? "nodes"
                : null;
    }
}
