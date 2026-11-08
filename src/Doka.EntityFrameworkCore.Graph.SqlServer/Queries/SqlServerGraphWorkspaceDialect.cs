using Microsoft.EntityFrameworkCore.Query;

namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Preserves native temporary-table scope and coordinate collation for shared workspaces.</summary>
internal sealed partial class SqlServerGraphWorkspaceDialect : GraphRelationalWorkspaceDialect
{
    internal static readonly SqlServerGraphWorkspaceDialect Instance = new();

    internal override bool CreationRollsBackWithSavepoint => true;

    internal override string InputOrdinalSql(
        string ordinal,
        string storeType
    ) => $$"""{{ordinal}} {{storeType}} IDENTITY(1,1) PRIMARY KEY""";

    internal override string CountInputSql(
        string table
    ) => $$"""SELECT COUNT_BIG(*) FROM {{table}}""";

    internal override string ReadInputPageSql(
        string table,
        string columns,
        string ordinal,
        string afterParameter,
        string takeParameter
    ) => $$"""
        SELECT TOP ({{takeParameter}}) {{ordinal}}, {{columns}}
        FROM {{table}}
        WHERE {{ordinal}} > {{afterParameter}}
        ORDER BY {{ordinal}}
        """;

    internal override string TemporaryName(
        string suffix
    ) => $$"""#{{suffix}}""";

    internal override string CreateTemporaryTableSql(
        string quotedName,
        string columns
    ) => $$"""CREATE TABLE {{quotedName}} ({{columns}})""";

    internal override string DropTemporaryTableSql(
        string quotedName
    ) => $$"""DROP TABLE {{quotedName}}""";

    internal override bool CanIndexLookup(
        IReadOnlyList<GraphNativeValueFacts> coordinates
    )
    {
        var bytes = 0;

        // WHY: Check the complete key width directly in the existing coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < coordinates.Count; index++)
        {
            var coordinate = coordinates[index];
            var width = coordinate.Mapping?.StoreTypeNameBase.ToLowerInvariant() switch
            {
                "bit" or "tinyint" => 1,
                "smallint" => 2,
                "int" or "real" => 4,
                "bigint" or "float" => 8,
                "uniqueidentifier" => 16,
                "varchar" or "char" or "binary" or "varbinary" when coordinate.MaxLength is > 0 =>
                    (long)coordinate.MaxLength,
                "nvarchar" or "nchar" when coordinate.MaxLength is > 0 => (long)coordinate.MaxLength * 2,
                _ => 0L,
            };

            if (width == 0)
            {
                return false;
            }

            if (width > 1700 - bytes)
            {
                return false;
            }

            bytes += (int)width;
        }

        return coordinates.Count is > 0 and <= 32 && bytes <= 1700;
    }

    internal override string CreateLookupIndexSql(
        string quotedTable,
        string quotedIndex,
        string quotedColumns
    ) => $$"""CREATE NONCLUSTERED INDEX {{quotedIndex}} ON {{quotedTable}} ({{quotedColumns}})""";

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

        return 2100;
    }

    internal override bool SupportsLongOffsets(
        DbContext context
    ) => context.GetService<IQueryCompilationContextFactory>()
        is GraphRelationalPagingCompilationContextFactory { IsQualified: true };
}
