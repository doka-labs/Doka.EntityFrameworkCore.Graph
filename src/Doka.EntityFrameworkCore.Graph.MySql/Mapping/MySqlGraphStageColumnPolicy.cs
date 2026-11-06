namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Describes only unused internal scratch defaults; source business generation remains unchanged.</summary>
internal static class MySqlGraphStageColumnPolicy
{
    internal const string FixedTimestampDefaultSql = "'2000-01-01 00:00:00'";
    private const string FixedTimestamp = "2000-01-01 00:00:00";

    /// <summary>Uses one native metadata policy for model declarations and runtime scratch SQL.</summary>
    internal static string? RequiredDefaultSql(
        RelationalTypeMapping mapping,
        bool nullable
    ) =>
        !nullable && MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) == "timestamp"
            ? FixedTimestampDefaultSql
            : null;

    /// <summary>Uses fresh observed native kind and nullability rather than CLR aliases.</summary>
    internal static string? RequiredDefaultSql(
        MySqlGraphNativeColumnFacts.Column column
    ) =>
        !column.Nullable && column.DataType.Equals("timestamp", StringComparison.OrdinalIgnoreCase)
            ? FixedTimestampDefaultSql
            : null;

    /// <summary>Allows a generated-default marker only for the exact unused required TIMESTAMP constant.</summary>
    internal static bool MatchesNativeProducer(
        MySqlGraphNativeColumnFacts.Column column,
        string? actual,
        string? extra,
        string? generation,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        if (generation is not (null or "")
            || !MatchesNativeDefault(column, actual, execution, cancellationToken))
        {
            return false;
        }

        // WHY: MySQL labels its catalog-rendered fixed TIMESTAMP constant DEFAULT_GENERATED.
        // The independently qualified constant cannot admit CURRENT_TIMESTAMP, ON UPDATE or computed values.
        return extra is null or "" || (RequiredDefaultSql(column) is not null && extra == "DEFAULT_GENERATED");
    }

    private static bool MatchesNativeDefault(
        MySqlGraphNativeColumnFacts.Column column,
        string? actual,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (RequiredDefaultSql(column) is null)
        {
            return actual is null || (column.Nullable && actual.Equals("NULL", StringComparison.OrdinalIgnoreCase));
        }

        if (actual is null)
        {
            return false;
        }

        if (IsFixedTimestamp(actual))
        {
            return true;
        }

        execution.Retain(1);

        try
        {
            return MySqlGraphSqlStringLexical.TryReadCatalogLiteral(
                    actual,
                    execution,
                    cancellationToken,
                    out var literal)
                && literal is not null
                && IsFixedTimestamp(literal);
        }
        finally
        {
            execution.Release(1);
        }
    }

    private static bool IsFixedTimestamp(
        string literal
    )
    {
        if (!literal.StartsWith(FixedTimestamp, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = literal.AsSpan(FixedTimestamp.Length);

        return suffix.IsEmpty
            || (suffix.Length is >= 2 and <= 7
                && suffix[0] == '.'
                && suffix[1..]
                    .IndexOfAnyExcept('0')
                < 0);
    }
}
