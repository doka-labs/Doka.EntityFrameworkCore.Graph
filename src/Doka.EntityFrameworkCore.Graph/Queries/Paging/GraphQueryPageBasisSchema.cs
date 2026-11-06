namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies actual copied native scalar domains before any source row is persisted.</summary>
internal static class GraphQueryPageBasisSchema
{
    internal static bool Same(
        IReadOnlyList<DbColumn> source,
        IReadOnlyList<DbColumn> copy,
        bool sqliteAffinity
    )
    {
        if (source.Count != copy.Count)
        {
            return false;
        }

        for (var index = 0; index < source.Count; index++)
        {
            var first = source[index];
            var second = copy[index];
            var names = sqliteAffinity
                ? SqliteAffinity(first.DataTypeName) == SqliteAffinity(second.DataTypeName)
                : string.Equals(first.DataTypeName, second.DataTypeName, StringComparison.OrdinalIgnoreCase);

            if (!names
                || first.DataType != second.DataType
                || (!sqliteAffinity
                    && (first.ColumnSize != second.ColumnSize
                        || first.NumericPrecision != second.NumericPrecision
                        || first.NumericScale != second.NumericScale)))
            {
                return false;
            }
        }

        return true;
    }

    internal static string SqliteAffinity(
        string? name
    )
    {
        // WHY: SQLite CTAS spells INTEGER affinity as INT. Comparing declaration strings would
        // reject equivalent native numeric domains; text order is independently excluded by qualification.
        var type = name?.ToUpperInvariant() ?? "";

        return type.Contains("INT", StringComparison.Ordinal)
            ? "INTEGER"
            : type.Contains("CHAR", StringComparison.Ordinal)
            || type.Contains("CLOB", StringComparison.Ordinal)
            || type.Contains("TEXT", StringComparison.Ordinal)
                ? "TEXT"
                : type.Length == 0 || type.Contains("BLOB", StringComparison.Ordinal)
                    ? "BLOB"
                    : type.Contains("REAL", StringComparison.Ordinal)
                    || type.Contains("FLOA", StringComparison.Ordinal)
                    || type.Contains("DOUB", StringComparison.Ordinal)
                        ? "REAL"
                        : "NUMERIC";
    }
}
