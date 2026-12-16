namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Frees one statement from the session's limit on the number of compared sort key bytes.</summary>
internal static class MySqlGraphExactSort
{
    // WHY: Both servers sort by at most max_sort_length bytes of a value and treat longer values with the same prefix
    // as equal. A window then splits or mixes its partitions: MariaDB 10.11.20 and MySQL 8.4.13 returned wrong
    // first-touch events without any diagnostic, and MariaDB from 11.8 adds warning 4202, which fails the operation.
    // Graph sorts mapped keys only. InnoDB indexes at most 3072 bytes, which are 768 utf8mb4 characters; a character
    // expands to at most 8 collation elements of three 2-byte levels, so no key weighs more than 36,864 bytes.
    // https://mariadb.com/docs/server/server-management/variables-and-modes/server-system-variables#max_sort_length
    // https://dev.mysql.com/doc/refman/8.4/en/server-system-variables.html#sysvar_max_sort_length
    // https://dev.mysql.com/doc/refman/8.4/en/innodb-limits.html
    private const string Setting = "max_sort_length=65535";

    // https://mariadb.com/docs/server/server-management/variables-and-modes/server-system-variables#max_recursive_iterations
    /// <summary>The recursion limit that MariaDB ships with since 10.6.</summary>
    internal const int DefaultRecursionLimit = 1000;

    // WHY: UNION DISTINCT over a finite pair set ends every walk by itself. The iterative search
    // visits the same pairs without a limit, so the server maximum only prevents a truncated result.
    /// <summary>Lifts the recursion limit for one MariaDB statement.</summary>
    internal const string UnlimitedRecursion = "max_recursive_iterations=4294967295";

    /// <summary>Marks an EF Core query whose command needs the setting.</summary>
    internal const string Tag = "doka-graph-exact-sort";

    /// <summary>Applies the limit to exactly this statement; the Host session keeps its own value.</summary>
    /// <param name="statement">One complete statement that starts with its keyword.</param>
    /// <param name="mariaDb">Whether the actual server reported the MariaDB family.</param>
    /// <param name="setting">Another MariaDB setting for the same statement, since the prefixes do not nest.</param>
    internal static string Apply(
        string statement,
        bool mariaDb,
        string? setting = null
    )
    {
        if (mariaDb)
        {
            // https://mariadb.com/kb/en/set-statement/
            return setting is null
                ? $"SET STATEMENT {Setting} FOR {statement}"
                : $"SET STATEMENT {setting}, {Setting} FOR {statement}";
        }

        // WHY: MySQL has no SET STATEMENT. It reads the hint only directly after the first keyword of the statement.
        // https://dev.mysql.com/doc/refman/8.4/en/optimizer-hints.html#optimizer-hints-set-var
        var keyword = statement.IndexOf(' ', StringComparison.Ordinal);

        return $"{statement[..keyword]} /*+ SET_VAR({Setting}) */{statement[keyword..]}";
    }
}
