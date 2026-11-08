namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Shares finite members, character sets and collations with the native staging authority.</summary>
    internal static string BulkType(
        Column column,
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        var sql = new StringBuilder();
        AppendStageType(sql, column, frame, cancellationToken);

        return sql.ToString();
    }
}
