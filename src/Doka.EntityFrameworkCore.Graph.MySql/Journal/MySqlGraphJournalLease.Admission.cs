namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalLease
{
    internal string ForwardIndex { get; private set; } = "PRIMARY";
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
            || !MySqlGraphJournalDefinition.Supports(binding.Descriptor)
            || !IsEligible(frame, binding, delta)
            || (await frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false)).IsMariaDb
            == definition.IsMySql
            || BindSources(binding.Descriptor, definition) is not var (node, edge))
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

        return await lease
            .BindReverseIndexAsync(binding.Context, definition.AccessSql, cancellationToken)
            .ConfigureAwait(false)
            ? lease
            : null;
    }

    /// <summary>Accepts only deltas whose result and accounting the event walk reproduces exactly.</summary>
    private static bool IsEligible<TGraphKey, TNodeKey>(
        MySqlGraphMutationScope frame,
        GraphMutationBinding<TGraphKey> binding,
        GraphReachabilityDeltaRequest<TGraphKey, TNodeKey> delta
    )
        where TGraphKey : notnull
        where TNodeKey : notnull => delta.SourcePredicate is null
        && delta.SelfPairs is not GraphSelfPairs.All
        && delta.AsOfUtc is null
        && binding.AsOfUtc is null
        && binding.Options.Algorithms?.MutationComparison is null
        && delta.Options is not { MaxExaminedTransitions: not null } and not { MaxRetainedSearchStates: not null }
        && frame.Execution is
        {
            Observations: null, RemainingTransitions: null, RemainingRetainedRecords: null,
            HasElapsedTimeLimit: false,
        }
        && binding.Graph.Key is int or long or string;

    /// <summary>Binds the mapped node and edge tables to the physical names of the definition.</summary>
    private static (GraphSourceDescriptor Node, GraphSourceDescriptor Edge)? BindSources(
        GraphModelDescriptor model,
        MySqlGraphJournalDefinition definition
    )
    {
        var instance = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance);
        var node = model.Sources.FirstOrDefault(source
            => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        var edge = model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge);

        return instance is null
            || node is null
            || edge is null
            || !(model.IsMultigraph
                ? GraphRelationalFactLayout.CoversNamedPairs(node, edge)
                : GraphRelationalFactLayout.Covers(node, edge))
            || !Matches(instance, definition.InstanceTable, definition.InstanceKey)
            || !Matches(node, definition.NodeTable, definition.NodeScope)
            || !Matches(edge, definition.EdgeTable, definition.EdgeScope)
            || !Coordinate(node.Key, definition.NodeKey)
            || !Coordinate(edge.SourceKey, definition.Source)
            || !Coordinate(edge.TargetKey, definition.Target)
            || edge.EdgeKind is not null
                ? null
                : (node, edge);
    }

    /// <summary>Runs the admission statement, which returns the reverse index only for a qualified schema.</summary>
    private async Task<bool> BindReverseIndexAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var index = await ReadScalarAsync(
                sql,
                static row => row.IsDBNull(0)
                    ? null
                    : row.GetString(0),
                null,
                1,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(index))
        {
            return false;
        }

        var helper = context.GetService<ISqlGenerationHelper>();

        // WHY: Only a saved group selects its forward index. The journal requires the primary edge key.
        if (index.Split(IndexSeparator) is [var forward, var reverse])
        {
            ForwardIndex = helper.DelimitIdentifier(forward);
            index = reverse;
        }

        ReverseIndex = helper.DelimitIdentifier(index);

        return true;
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
