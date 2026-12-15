namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalLease
{
    internal string ReverseIndex { get; private set; } = string.Empty;
    internal MySqlGraphJournalDefinition Definition { get; }

    /// <summary>Qualifies the current installation before the first graph lock or Host callback.</summary>
    internal static async ValueTask<MySqlGraphJournalLease?> TryBindAsync<TGraphKey, TNodeKey>(
        MySqlGraphMutationScope frame,
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> delta,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        if (MySqlGraphJournalDefinition.Resolve(binding.Context, binding.Descriptor.Identity) is not { } definition
            || delta.SourcePredicate is not null
            || delta.SelfPairs is GraphSelfPairs.All
            || delta.AsOfUtc is not null
            || binding.AsOfUtc is not null
            || binding.Options.Algorithms?.MutationComparison is not null
            || delta.Options is { MaxExaminedTransitions: not null } or { MaxRetainedSearchStates: not null }
            || frame.Execution is not
            {
                Observations: null, RemainingTransitions: null, RemainingRetainedRecords: null,
                HasElapsedTimeLimit: false,
            }
            || !MySqlGraphJournalDefinition.Supports(binding.Descriptor)
            || binding.Graph.Key is not (int or long or string)
            || (await frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false)).IsMariaDb
            == definition.IsMySql)
        {
            return null;
        }

        var model = binding.Descriptor;
        var instance = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance);
        var node = model.Sources.FirstOrDefault(source
            => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        var edge = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge);

        if (instance is null
            || node is null
            || edge is null
            || !GraphRelationalFactLayout.Covers(node, edge)
            || !Matches(instance, definition.InstanceTable, definition.InstanceKey)
            || !Matches(node, definition.NodeTable, definition.NodeScope)
            || !Matches(edge, definition.EdgeTable, definition.EdgeScope)
            || !Coordinate(node.Key, definition.NodeKey)
            || !Coordinate(edge.SourceKey, definition.Source)
            || !Coordinate(edge.TargetKey, definition.Target)
            || edge.EdgeKind is not null)
        {
            return null;
        }

        var lease = new MySqlGraphJournalLease(frame, binding.Graph.Key, node, edge, definition);

        // WHY: MySQL resolves table references before evaluating IF. Check existence separately,
        // then acquire all metadata locks and requalify the complete installation in AccessSql.
        if (definition.IsMySql)
        {
            const string presence = """
                SELECT COUNT(*) FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ('doka_graph_capture', 'doka_graph_changes')
                    AND ENGINE = 'InnoDB' AND TABLE_TYPE = 'BASE TABLE'
                """;

            if (await lease
                    .ReadScalarAsync(presence, static row => row.GetInt64(0), null, 1, cancellationToken)
                    .ConfigureAwait(false)
                != 2)
            {
                return null;
            }
        }

        var index = await lease
            .ReadScalarAsync(
                definition.AccessSql,
                static row => row.IsDBNull(0)
                    ? null
                    : row.GetString(0),
                null,
                1,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(index))
        {
            return null;
        }

        lease.ReverseIndex = binding
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(index);

        return lease;
    }

    private static bool Matches(
        GraphSourceDescriptor source,
        string table,
        string key
    ) => source.Metadata.GetTableName() == table
        && source.Metadata.GetSchema() is null
        && MySqlGraphIdentityFacts.IsPlainHostSource(source)
        && Coordinate(source.GraphKey, key);

    private static bool Coordinate(
        GraphKeyDescriptor? key,
        string column
    ) => MySqlGraphJournalDefinition.Column(key) == column;
}
