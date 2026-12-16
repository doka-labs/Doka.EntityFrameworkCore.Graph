namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalLease
{
    // WHY: No identifier can contain this character.
    private const char IndexSeparator = '\0';

    // WHY: The definition depends only on the immutable mapping. A failed layout is also final for it.
    private static readonly ConditionalWeakTable<GraphModelDescriptor, SavedLayout> s_savedLayouts = new();

    /// <summary>Gets whether the events come from one verified Host save instead of installed triggers.</summary>
    private bool IsSaved { get; init; }

    /// <summary>Qualifies a group of one Host save, whose verified changes replace the triggers.</summary>
    /// <remarks>
    /// The save publishes every edge that EF Core writes. Only a trigger or a referential action could change another
    /// edge, so the catalog must exclude both while this transaction holds the metadata locks of the graph tables.
    /// </remarks>
    internal static async ValueTask<MySqlGraphJournalLease?> TryBindSavedAsync<TGraphKey, TNodeKey>(
        MySqlGraphMutationScope frame,
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> delta,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        if (!MySqlGraphJournalDefinition.IsStatic(binding.Descriptor)
            || !IsEligible(frame, binding, delta))
        {
            return null;
        }

        var facts = await frame
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var layout = s_savedLayouts.GetValue(
            binding.Descriptor,
            static descriptor => new SavedLayout(
                SavedDefinition(descriptor, mySql: false),
                SavedDefinition(descriptor, mySql: true)));

        if ((facts.IsMariaDb
                ? layout.MariaDb
                : layout.MySql) is not { } definition
            || BindSources(binding.Descriptor, definition) is not var (node, edge))
        {
            return null;
        }

        var lease = new MySqlGraphJournalLease(frame, binding.Graph.Key, node, edge, definition) { IsSaved = true };

        return await lease
            .BindReverseIndexAsync(binding.Context, SavedAccessSql(definition), cancellationToken)
            .ConfigureAwait(false)
            ? lease
            : null;
    }

    private static MySqlGraphJournalDefinition? SavedDefinition(
        GraphModelDescriptor model,
        bool mySql
    )
    {
        var instance = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance);
        var node = model.Sources.FirstOrDefault(source
            => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        var edge = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge);
        string?[] names =
        [
            instance?.Metadata.GetTableName(),
            MySqlGraphJournalDefinition.Column(instance?.GraphKey),
            node?.Metadata.GetTableName(),
            MySqlGraphJournalDefinition.Column(node?.GraphKey),
            MySqlGraphJournalDefinition.Column(node?.Key),
            edge?.Metadata.GetTableName(),
            MySqlGraphJournalDefinition.Column(edge?.GraphKey),
            MySqlGraphJournalDefinition.Column(edge?.SourceKey),
            MySqlGraphJournalDefinition.Column(edge?.TargetKey),
        ];

        // WHY: The walk writes these names into catalog literals. Other legal names keep the full comparison.
        if (names.Any(name => name is not { Length: > 0 and <= 64 }
            || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_')))
        {
            return null;
        }

        return new MySqlGraphJournalDefinition(
            names[0]!,
            names[1]!,
            names[2]!,
            names[3]!,
            names[4]!,
            names[5]!,
            names[6]!,
            names[7]!,
            names[8]!,
            legacy: false,
            mySql);
    }

    // WHY: A trigger on any table can write an edge while the save changes that table. The empty locking read
    // holds the metadata locks first, so neither a trigger nor an action can appear on the graph tables afterwards.
    private static string SavedAccessSql(
        MySqlGraphJournalDefinition mapping
    )
    {
        var locked = $"""
            FROM `{mapping.InstanceTable}` i, `{mapping.NodeTable}` n, `{mapping.EdgeTable}` e WHERE 0 FOR UPDATE
            """;

        // WHY: MariaDB lists the triggers of every table that the account can write. MySQL returns an empty list to an
        // account without the TRIGGER privilege, so only an explicit grant for the whole schema makes that list a
        // proof. Partial revocations can limit a global grant and keep the full comparison. A schema grant stores an
        // underscore with its escape character.
        const string account = """
            CONCAT(CHAR(39), REPLACE(CURRENT_USER(), '@', CONCAT(CHAR(39), '@', CHAR(39))), CHAR(39))
            """;

        var visible = mapping.IsMySql
            ? $"""
            @@GLOBAL.partial_revokes = 0
            AND (EXISTS (SELECT 1 FROM information_schema.USER_PRIVILEGES
                    WHERE BINARY GRANTEE = BINARY {account} AND PRIVILEGE_TYPE = 'TRIGGER')
                OR EXISTS (SELECT 1 FROM information_schema.SCHEMA_PRIVILEGES
                    WHERE BINARY GRANTEE = BINARY {account} AND PRIVILEGE_TYPE = 'TRIGGER'
                        AND BINARY REPLACE(TABLE_SCHEMA, CONCAT(CHAR(92), '_'), '_') = BINARY DATABASE()))
            """
            : "TRUE";

        var proof = $"""
            @@session.foreign_key_checks = 1 AND {visible}
            AND NOT EXISTS (SELECT 1 FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA = DATABASE())
            AND NOT EXISTS (SELECT 1 FROM information_schema.REFERENTIAL_CONSTRAINTS
                WHERE CONSTRAINT_SCHEMA = DATABASE()
                AND TABLE_NAME IN ('{mapping.InstanceTable}', '{mapping.NodeTable}', '{mapping.EdgeTable}')
                AND (DELETE_RULE NOT IN ('NO ACTION', 'RESTRICT') OR UPDATE_RULE NOT IN ('NO ACTION', 'RESTRICT')))
            """;

        var index = $"""
            SELECT CONCAT(({MySqlGraphJournalCatalog.EndpointIndexSql(mapping, mapping.Source, mapping.Target)}),
                CHAR(0 USING utf8mb4),
                ({MySqlGraphJournalCatalog.EndpointIndexSql(mapping, mapping.Target, mapping.Source)}))
            """;

        return mapping.IsMySql
            ? $"SELECT IF((SELECT COUNT(*) {locked}) = 0 AND {proof}, ({index}), NULL)"
            : $"""
            BEGIN NOT ATOMIC
                DECLARE dg_locked BIGINT;
                SELECT COUNT(*) INTO dg_locked {locked};
                SELECT IF(dg_locked = 0 AND {proof}, ({index}), NULL);
            END
            """;
    }

    /// <summary>Stages the verified changes of the completed save in the private event table of this session.</summary>
    internal async Task StageAsync(
        Func<string, CancellationToken, Task> append,
        CancellationToken cancellationToken
    )
    {
        await OpenEventsAsync(cancellationToken)
            .ConfigureAwait(false);

        await append("doka_graph_changes", cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Retains the stored key of a removed endpoint that the live node table no longer provides.</summary>
    /// <param name="graph">The bound graph key parameter.</param>
    /// <param name="removed">A relation with one column k that holds the endpoints of removed edges.</param>
    internal string RetiredNodesSql(
        string graph,
        string removed
    ) => $"""
        INSERT INTO doka_graph_changes (owner_id, kind, old_source, old_target, new_source, new_target)
        SELECT DISTINCT CONNECTION_ID(), 'N', gone.k, NULL, NULL, NULL FROM ({removed}) AS gone
        LEFT JOIN `{Definition.NodeTable}` AS n ON n.`{Definition.NodeScope}` = {graph}
            AND n.`{Definition.NodeKey}` = gone.k
        WHERE n.`{Definition.NodeKey}` IS NULL
            OR CAST(n.`{Definition.NodeKey}` AS BINARY) <> CAST(gone.k AS BINARY)
        LOCK IN SHARE MODE
        """;

    private sealed record SavedLayout(
        MySqlGraphJournalDefinition? MariaDb,
        MySqlGraphJournalDefinition? MySql
    );
}
