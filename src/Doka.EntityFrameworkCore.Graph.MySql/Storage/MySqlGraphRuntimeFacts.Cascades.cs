namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphRuntimeFacts
{
    // WHY: Only the SQL shape is immutable. Every native entry checks the current database,
    // including existing schemas that have not applied the model's protective migration.
    private static readonly ConditionalWeakTable<GraphAdjacencyDescriptor, string> s_cascadeChecks = new();

    internal ValueTask RequireCompleteCascadesAsync(
        MySqlGraphSession session,
        GraphAdjacencyDescriptor adjacency,
        CancellationToken cancellationToken
    ) => RequireCompleteCascadesAsync(new Access(session), adjacency, cancellationToken);

    internal ValueTask RequireCompleteCascadesAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        GraphAdjacencyDescriptor adjacency,
        CancellationToken cancellationToken
    ) => RequireCompleteCascadesAsync(new Access(lease, execution), adjacency, cancellationToken);

    private async ValueTask RequireCompleteCascadesAsync(
        Access access,
        GraphAdjacencyDescriptor adjacency,
        CancellationToken cancellationToken
    )
    {
        if (!SqlLayerCascades
            && !MySqlGraphCascadeGuards.Selected(access.Context.Model))
        {
            return;
        }

        var sql = s_cascadeChecks.GetValue(adjacency, static model => CascadeCheck(model));

        if (!await ReadForeignKeyFlagAsync(access, sql, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The adjacency cascade layout is unsafe or incomplete. Apply the UseMySqlGraphCascadeGuards "
                + "migration or use innodb_native_foreign_keys=ON with the original cascade layout.");
        }
    }

    private static string CascadeCheck(
        GraphAdjacencyDescriptor adjacency
    )
    {
        List<string> checks = [];
        HashSet<IEntityType> guarded = [];

        foreach (var original in adjacency.Originals)
        {
            var owner = (IEntityType)original.WitnessTuple[0].Metadata.DeclaringType;
            var edge = Name(original.PrincipalTable.Name);
            if (MySqlGraphCascadeGuards.Selected(owner.Model))
            {
                if (guarded.Add(owner))
                {
                    RequireTriggers(owner, checks);
                }

                // WHY: Even an empty second cascading dependent recreates the MySQL 9.7.4 defect.
                checks.Add(
                    $"""
                    NOT EXISTS (SELECT 1 FROM information_schema.REFERENTIAL_CONSTRAINTS
                        WHERE UNIQUE_CONSTRAINT_SCHEMA=DATABASE() AND REFERENCED_TABLE_NAME={edge}
                        AND DELETE_RULE='CASCADE')
                    """);
            }
            else
            {
                var child = Name(owner.GetTableName()!);
                checks.Add(
                    $"""
                    EXISTS (SELECT 1 FROM information_schema.REFERENTIAL_CONSTRAINTS
                        WHERE CONSTRAINT_SCHEMA=DATABASE() AND TABLE_NAME={child} AND DELETE_RULE='CASCADE'
                        AND UNIQUE_CONSTRAINT_SCHEMA=DATABASE() AND REFERENCED_TABLE_NAME={edge})
                    """);

                // WHY: The SQL-layer defect requires two paths from the same parent to this
                // original. Count constraints, not columns of a composite foreign key.
                checks.Add(
                    $"""
                    NOT EXISTS (SELECT 1 FROM information_schema.REFERENTIAL_CONSTRAINTS
                        WHERE CONSTRAINT_SCHEMA=DATABASE() AND TABLE_NAME={edge} AND DELETE_RULE='CASCADE'
                        GROUP BY UNIQUE_CONSTRAINT_SCHEMA, REFERENCED_TABLE_NAME HAVING COUNT(*) > 1)
                    """);
            }
        }

        return $"SELECT IF({string.Join(" AND ", checks)}, 1, 0)";
    }

    private static void RequireTriggers(
        IEntityType owner,
        List<string> checks
    )
    {
        List<MySqlGraphCascadeGuards.Guard> guards = [];
        HashSet<IForeignKey> relationships = [];
        MySqlGraphCascadeGuards.AddGuards(owner, guards, relationships);

        if (guards.Count == 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The adjacency model contains no restrictive original witness.");
        }

        // WHY: An unchanged trigger can delete a witness while its edge survives when a host
        // cascade goes missing or changes columns. Verify every key used to derive the predicates.
        foreach (var relationship in relationships)
        {
            checks.Add(RelationshipCheck(relationship));
        }

        foreach (var guard in guards)
        {
            var hash = MySqlGraphCascadeGuards.Guard.Digest(guard.Body);
            checks.Add(
                $"""
                EXISTS (SELECT 1 FROM information_schema.TRIGGERS
                    WHERE TRIGGER_SCHEMA=DATABASE() AND TRIGGER_NAME='{guard.Name}'
                    AND EVENT_OBJECT_TABLE={Name(guard.Table)} AND EVENT_MANIPULATION='DELETE'
                    AND ACTION_TIMING='BEFORE' AND UPPER(SHA2(ACTION_STATEMENT, 256))='{hash}')
                """);
        }
    }

    /// <summary>Proves the ordered trigger join and action without a round trip per key.</summary>
    private static string RelationshipCheck(
        IForeignKey foreign
    )
    {
        var table = StoreObjectIdentifier.Table(foreign.DeclaringEntityType.GetTableName()!);
        var parent = StoreObjectIdentifier.Table(foreign.PrincipalEntityType.GetTableName()!);
        var constraint = foreign.GetConstraintName(table, parent)
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The adjacency guard relationship has no native name.");

        var action = MySqlGraphNativeForeignKeyFacts.NativeDeleteRule(foreign.DeleteBehavior);
        var count = foreign.Properties.Count.ToString(CultureInfo.InvariantCulture);
        var parts = new string[foreign.Properties.Count];

        for (var index = 0; index < parts.Length; index++)
        {
            var position = (index + 1).ToString(CultureInfo.InvariantCulture);
            var column = Name(
                foreign
                    .Properties[index]
                    .GetColumnName(table)!);

            var reference = Name(
                foreign
                    .PrincipalKey
                    .Properties[index]
                    .GetColumnName(parent)!);

            parts[index] = $"""
                SUM(k.ORDINAL_POSITION={position} AND BINARY k.COLUMN_NAME={column}
                    AND BINARY k.REFERENCED_COLUMN_NAME={reference})=1
                """;
        }

        return $"""
            EXISTS (SELECT COUNT(*) FROM information_schema.KEY_COLUMN_USAGE k
                JOIN information_schema.REFERENTIAL_CONSTRAINTS r
                  ON r.CONSTRAINT_SCHEMA=k.CONSTRAINT_SCHEMA AND r.TABLE_NAME=k.TABLE_NAME
                  AND r.CONSTRAINT_NAME=k.CONSTRAINT_NAME
                WHERE k.TABLE_SCHEMA=DATABASE() AND k.REFERENCED_TABLE_SCHEMA=DATABASE()
                  AND BINARY k.TABLE_NAME={Name(table.Name)} AND BINARY k.REFERENCED_TABLE_NAME={Name(parent.Name)}
                  AND BINARY k.CONSTRAINT_NAME={Name(constraint)} AND r.UPDATE_RULE IN ('RESTRICT','NO ACTION')
                  AND r.MATCH_OPTION='NONE' AND IF(r.DELETE_RULE='NO ACTION','RESTRICT',r.DELETE_RULE)='{action}'
                HAVING COUNT(*)={count} AND {string.Join(" AND ", parts)})
            """;
    }

    // WHY: Encode names as literal bytes independent of the session's string escape mode.
    private static string Name(
        string value
    ) => $"CONVERT(X'{Convert.ToHexString(Encoding.UTF8.GetBytes(value))}' USING utf8mb4)";
}
