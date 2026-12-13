namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Preserves native temporary-table scope and coordinate collation for shared workspaces.</summary>
internal sealed partial class SqliteGraphWorkspaceDialect : GraphRelationalWorkspaceDialect
{
    internal static readonly SqliteGraphWorkspaceDialect Instance = new();

    internal override bool SupportsTextSeeks => true;

    internal override bool SupportsRecursiveClosure => true;

    // WHY: SQLite can flatten a borrowed projection into two independent principal scans
    // before probing the edge. Repeated recursive expansion then multiplies those scans.
    internal override bool MaterializeBorrowedPairs => true;

    internal override bool CreationRollsBackWithSavepoint => true;

    internal override bool RequiresScalarOrderCollation => true;

    internal override string MatchResult(
        string left,
        string right
    ) => $$"""{{left}} IS {{right}}""";

    internal override string InputOrdinalSql(
        string ordinal,
        string storeType
    ) => $$"""{{ordinal}} INTEGER PRIMARY KEY""";

    internal override string CountInputSql(
        string table
    ) => $$"""SELECT COUNT(*) FROM {{table}}""";

    internal override string ReadInputPageSql(
        string table,
        string columns,
        string ordinal,
        string afterParameter,
        string takeParameter
    ) => $$"""
        SELECT {{ordinal}}, {{columns}}
        FROM {{table}}
        WHERE {{ordinal}} > {{afterParameter}}
        ORDER BY {{ordinal}}
        LIMIT {{takeParameter}}
        """;

    internal override string TemporaryName(
        string suffix
    ) => suffix;

    internal override string CreateTemporaryTableSql(
        string quotedName,
        string columns
    ) => $$"""CREATE TEMPORARY TABLE {{quotedName}} ({{columns}})""";

    internal override string DropTemporaryTableSql(
        string quotedName
    ) => $$"""DROP TABLE temp.{{quotedName}}""";

    internal override bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates
    ) => coordinates.Count is > 0 and <= 2000
        && coordinates.All(coordinate =>
            coordinate.Mapping?.StoreTypeNameBase.ToUpperInvariant() is "INTEGER" or "REAL"
            || (coordinate.Mapping?.StoreTypeNameBase.ToUpperInvariant() == "TEXT"
                && (coordinate.ProviderClrType == typeof(Guid) || coordinate.MaxLength is > 0)));

    internal override bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates,
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);
        var native = session.Context.Database.GetDbConnection() as SqliteConnection;

        return CanIndexLookup(coordinates)
            && native?.Handle is { } handle
            && coordinates.Count <= raw.sqlite3_limit(handle, raw.SQLITE_LIMIT_COLUMN, -1);
    }

    internal override string CreateLookupIndexSql(
        string quotedTable,
        string quotedIndex,
        string quotedColumns
    ) => $$"""CREATE INDEX temp.{{quotedIndex}} ON {{quotedTable}} ({{quotedColumns}})""";

    internal override string CollationSql(
        GraphNativeValueFacts value,
        ISqlGenerationHelper sql
    ) => value.Collation is { } collation
        ? $$""" COLLATE {{sql.DelimitIdentifier(collation)}}"""
        : string.Empty;

    internal override int MaximumParameters(
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);
        var native = session.Context.Database.GetDbConnection() as SqliteConnection;

        if (native?.Handle is not { } handle)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The SQLite workspace requires its actual open native handle.");
        }

        // WHY: SQLite permits a per-connection limit below the build default. Reading it with -1
        // observes the actual capacity without changing the Host's configured native limit.
        var maximum = raw.sqlite3_limit(handle, raw.SQLITE_LIMIT_VARIABLE_NUMBER, -1);

        return maximum > 0
            ? maximum
            : throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The actual SQLite connection exposes no usable parameter capacity.");
    }

    internal override bool SupportsLongOffsets(
        DbContext context
    ) => context.GetService<IQueryCompilationContextFactory>()
        is GraphRelationalPagingCompilationContextFactory { IsQualified: true };
}
