namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies actual trigger visibility for page DML on the already locked original table.</summary>
internal static class MySqlGraphIndependentEdgeCheck
{
    internal static async Task<bool> AllowsAsync(
        MySqlGraphWriteProtection protection,
        GraphIndependentEdgePlan plan,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();
        var frame = protection.Frame;
        var runtime = await frame
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var text = frame
            .Lease
            .Context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string));

        var metadata = plan.Source.Metadata;

        if (text is null
            || metadata.GetTableName() is not { } table)
        {
            return false;
        }

        // WHY: An empty TRIGGERS result can mean that the connected account cannot see the rows.
        // Require an explicit matching privilege. Ambiguous grants, including possible partial
        // revocations on MySQL, keep the point writer without requiring extra Host privileges.
        var grants = runtime.IsMariaDb
            ? "TRUE"
            : "@@GLOBAL.partial_revokes = 0";

        var sql = $$"""
            SELECT {{grants}}
                AND (
                    EXISTS (SELECT 1 FROM information_schema.USER_PRIVILEGES
                        WHERE BINARY GRANTEE = BINARY account_name AND PRIVILEGE_TYPE = 'TRIGGER')
                    OR EXISTS (SELECT 1 FROM information_schema.SCHEMA_PRIVILEGES
                        WHERE BINARY GRANTEE = BINARY account_name AND PRIVILEGE_TYPE = 'TRIGGER'
                            AND BINARY TABLE_SCHEMA = BINARY db_name)
                    OR EXISTS (SELECT 1 FROM information_schema.TABLE_PRIVILEGES
                        WHERE BINARY GRANTEE = BINARY account_name AND PRIVILEGE_TYPE = 'TRIGGER'
                            AND BINARY TABLE_SCHEMA = BINARY db_name AND BINARY TABLE_NAME = BINARY @edge_table))
                AND NOT EXISTS (SELECT 1 FROM information_schema.TRIGGERS
                    WHERE EVENT_OBJECT_SCHEMA = db_name AND EVENT_OBJECT_TABLE = @edge_table)
            FROM (SELECT COALESCE(@edge_schema, DATABASE()) AS db_name,
                CONCAT(CHAR(39), REPLACE(CURRENT_USER(), '@', CONCAT(CHAR(39), '@', CHAR(39))), CHAR(39))
                    AS account_name) AS qualification
            """;

        MySqlGraphParameter[] parameters =
        [
            new("edge_table", text, table, false),
            new("edge_schema", text, metadata.GetSchema(), true),
        ];

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var qualified = false;

        try
        {
            var result = await MySqlGraphCommand
                .ReadMappedNativeAsync(frame, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            reader = result.Reader;
            var native = result.NativeReader
                ?? throw GraphRelationalMutationRows.Invariant("Trigger qualification requires a native reader.");

            qualified = await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                && native.GetInt64(0) == 1
                && !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                && !await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return qualified;
    }
}
