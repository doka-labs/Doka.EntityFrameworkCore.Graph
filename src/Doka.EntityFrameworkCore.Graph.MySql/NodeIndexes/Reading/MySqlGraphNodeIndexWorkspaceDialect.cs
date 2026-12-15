namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Uses the native adapter's connection-local InnoDB workspace contract for index graph domains.</summary>
internal sealed class MySqlGraphNodeIndexWorkspaceDialect : GraphRelationalWorkspaceDialect
{
    internal static readonly MySqlGraphNodeIndexWorkspaceDialect Instance = new();

    internal override bool CreationRollsBackWithSavepoint => false;

    internal override string InputOrdinalSql(
        string ordinal,
        string storeType
    ) => $$"""{{ordinal}} {{storeType}} NOT NULL AUTO_INCREMENT PRIMARY KEY""";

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
        SELECT {{ordinal}}, {{columns}} FROM {{table}}
        WHERE {{ordinal}} > {{afterParameter}} ORDER BY {{ordinal}} LIMIT {{takeParameter}}
        """;

    internal override string TemporaryName(
        string suffix
    ) => suffix;

    internal override string CreateTemporaryTableSql(
        string quotedName,
        string columns
    ) => $$"""CREATE TEMPORARY TABLE {{quotedName}} ({{columns}}) ENGINE=InnoDB ROW_FORMAT=DYNAMIC""";

    internal override string DropTemporaryTableSql(
        string quotedName
    ) => $$"""DROP TEMPORARY TABLE {{quotedName}}""";

    internal override string CollationSql(
        GraphNativeValueFacts value,
        ISqlGenerationHelper sql
    )
    {
        var charset = value.CharacterSet is { } characterSet
            ? $$""" CHARACTER SET {{sql.DelimitIdentifier(characterSet.Value)}}"""
            : string.Empty;

        var collation = value.Collation is { } name
            ? $$""" COLLATE {{sql.DelimitIdentifier(name)}}"""
            : string.Empty;

        return $"""{charset}{collation}""";
    }

    internal override int MaximumParameters(
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);

        // WHY: COM_STMT_PREPARE_OK encodes num_params as the native protocol's unsigned two-byte integer.
        return ushort.MaxValue;
    }

    internal override bool SupportsLongOffsets(
        DbContext context
    ) => context.GetService<IQueryCompilationContextFactory>() is MySqlGraphPagingCompilationContextFactory
    {
        IsQualified: true,
    };
}
