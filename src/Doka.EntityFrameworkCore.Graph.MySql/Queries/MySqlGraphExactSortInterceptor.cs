namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Applies <see cref="MySqlGraphExactSort" /> to the Graph reads that EF Core translates and executes.</summary>
/// <remarks>
/// EF Core has no query operator for a statement setting. Graph marks these reads with a query tag, which EF Core writes
/// as a comment line before the statement. Every other command, including the Host's own queries, stays untouched.
/// </remarks>
internal sealed class MySqlGraphExactSortInterceptor : DbCommandInterceptor
{
    private const string Header = $"-- {MySqlGraphExactSort.Tag}\n";

    /// <summary>Replaces the marker of a Graph read with the statement setting; an unmarked command stays as it is.</summary>
    internal static void Apply(
        DbCommand command,
        DbContext? context
    )
    {
        var sql = command.CommandText;
        if (context is null
            || !sql.StartsWith("-- ", StringComparison.Ordinal))
        {
            return;
        }

        // WHY: Tags of the Host can precede or follow the marker. They stay in front of the statement, because MySQL
        // reads its hint only directly after the first keyword.
        var start = 0;
        while (start < sql.Length
            && (sql[start] is '\n' or '\r'
                || sql
                    .AsSpan(start)
                    .StartsWith("--", StringComparison.Ordinal)))
        {
            var end = sql.IndexOf('\n', start);
            if (end < 0)
            {
                return;
            }

            start = end + 1;
        }

        var comments = sql[..start];
        var marker = ("\n" + comments).IndexOf("\n" + Header, StringComparison.Ordinal);
        if (marker < 0)
        {
            return;
        }

        var remaining = comments
            .Remove(marker, Header.Length)
            .TrimStart('\r', '\n');

        command.CommandText = remaining + MySqlGraphExactSort.Apply(sql[start..], context.Database.IsMariaDb());
    }

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Apply(command, eventData.Context);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Apply(command, eventData.Context);

        return ValueTask.FromResult(result);
    }
}
