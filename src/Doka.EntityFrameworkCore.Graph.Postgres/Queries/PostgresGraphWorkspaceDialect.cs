namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Preserves native temporary-table scope and coordinate collation for shared workspaces.</summary>
internal sealed partial class PostgresGraphWorkspaceDialect : GraphRelationalWorkspaceDialect
{
    internal static readonly PostgresGraphWorkspaceDialect Instance = new();

    internal override bool SupportsRecursiveClosure => true;

    internal override bool SupportsLateralJoin => true;

    internal override bool CreationRollsBackWithSavepoint => true;

    internal override bool AscendingNullsFirst => false;

    internal override string InputOrdinalSql(
        string ordinal,
        string storeType
    ) => $$"""{{ordinal}} {{storeType}} GENERATED ALWAYS AS IDENTITY PRIMARY KEY""";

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
    ) => $$"""CREATE TEMPORARY TABLE {{quotedName}} ({{columns}}) ON COMMIT PRESERVE ROWS""";

    internal override string DropTemporaryTableSql(
        string quotedName
    ) => $$"""DROP TABLE {{quotedName}}""";

    // WHY: Offline schema declaration uses PostgreSQL's standard build profile, not a native
    // observation. Every actual session independently qualifies its own capacity before use.
    internal override bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates
    ) => CompleteTupleBytes(coordinates, 32, 4) is { } bytes && bytes <= MaximumTupleBytes(8192);

    internal override bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates,
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);

        var limits = PostgresGraphReadPlatform.GetLookupLimits(session);

        return CompleteTupleBytes(coordinates, limits.MaximumKeys, limits.MaximumCharacterBytes) is { } bytes
            && bytes <= MaximumTupleBytes(limits.BlockSize);
    }

    /// <summary>Sizes one complete uncompressed B-tree tuple, or null when a coordinate has no bounded width.</summary>
    internal static long? CompleteTupleBytes(
        IReadOnlyList<GraphNativeValueFacts> coordinates,
        int maximumKeys,
        int maximumCharacterBytes
    )
    {
        if (coordinates.Count == 0
            || coordinates.Count > maximumKeys)
        {
            return null;
        }

        // WHY: Include the index tuple header and full native null bitmap, then conservatively
        // align each complete uncompressed datum. Compression is never required for correctness.
        var bytes = Align(8L + (maximumKeys + 7L) / 8);

        // WHY: Accumulate aligned tuple widths directly from the ordered coordinate list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < coordinates.Count; index++)
        {
            var coordinate = coordinates[index];
            var width = coordinate.Mapping?.StoreTypeNameBase.ToLowerInvariant() switch
            {
                "boolean" => 1,
                "smallint" => 2,
                "integer" or "real" => 4,
                "bigint" or "double precision" => 8,
                "uuid" => 16,
                "character varying" or "varchar" or "character" or "char" or "bpchar" when coordinate.MaxLength is > 0
                    => 4L + (long)coordinate.MaxLength * maximumCharacterBytes,
                _ => 0L,
            };

            if (width == 0)
            {
                return null;
            }

            bytes += Align(width);
        }

        return bytes;
    }

    // WHY: PostgreSQL's BTMaxItemSize reserves page header/line pointers, B-tree opaque state
    // and a heap TID tiebreaker before its one-third-page limit. MAXALIGN eight is conservative.
    private static int MaximumTupleBytes(
        int blockSize
    ) => Math.Min(0x1fff, (blockSize - 40 - 16) / 3 / 8 * 8 - 8);

    private static long Align(
        long bytes
    ) => (bytes + 7) / 8 * 8;

    internal override string CreateLookupIndexSql(
        string quotedTable,
        string quotedIndex,
        string quotedColumns
    ) => $$"""CREATE INDEX {{quotedIndex}} ON {{quotedTable}} USING btree ({{quotedColumns}})""";

    internal override string CollationSql(
        GraphNativeValueFacts value,
        ISqlGenerationHelper sql
    ) => value.Collation is { } collation
        ? $$""" COLLATE {{sql.DelimitIdentifier(collation, value.CollationSchema)}}"""
        : string.Empty;

    internal override int MaximumParameters(
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);

        return 65535;
    }

    internal override bool SupportsLongOffsets(
        DbContext context
    ) => context.GetService<IQueryCompilationContextFactory>() is GraphRelationalPagingCompilationContextFactory
    {
        IsQualified: true,
    };
}
