namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: The shortcut requires immutable scalar identities and no accounting differences.
    // Fixed-width character domains can normalize padding on a native round trip.
    private bool CanBuffer() => Scope.Execution is
        {
            Observations: null, RemainingTransitions: null, RemainingRetainedRecords: null, HasElapsedTimeLimit: false,
        }
        && _binding.Options.Algorithms?.MutationComparison is null
        && MySqlGraphJournalDefinition.Supports(_binding.Descriptor)
        && typeof(TNodeKey) == typeof(string)
        && typeof(TEdgeKey) == typeof(SimpleEdgeKey<string>)
        && IsVariableText(_nodes)
        && typeof(TGraphKey) == typeof(string)
        && MySqlGraphWorksetModelPolicy.GraphKey(_binding.Descriptor) is { } graph
        && IsVariableText(graph);

    internal static bool IsVariableText(
        GraphKeyDescriptor key
    ) => MySqlGraphJournalDefinition.Column(key) is not null
        && key.Components is [{ NativeMapping: { Converter: null } mapping }]
        && mapping.StoreTypeNameBase.Equals("varchar", StringComparison.OrdinalIgnoreCase);

    // WHY: A reentrant command must not create another role. A failed initialization stays
    // failed for all subsequent native reads within the same handing callback.
    private Task<string> PrepareAsync(
        GraphEffectLifetime lifetime,
        CancellationToken cancellationToken
    )
    {
        if (Interlocked.Exchange(ref _preparing, 1) != 0)
        {
            throw new InvalidOperationException("The direct effect source is being prepared.");
        }

        try
        {
            // WHY: Drain native preparation with the reader even if the callback returns early.
            _materialization ??= MaterializeAsync(cancellationToken);

            return lifetime.TrackAsync(_materialization, cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _preparing, 0);
        }
    }

    private async Task<string> MaterializeAsync(
        CancellationToken cancellationToken
    )
    {
        _address ??= await _table
            .CreateAsync(cancellationToken)
            .ConfigureAwait(false);

        if (_hostRows is not null)
        {
            await SpillHostRowsAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        return _address;
    }

    /// <summary>Copies the verified structural changes of one Host save into the private event table.</summary>
    internal async Task AppendEventsAsync(
        MySqlGraphJournalLease journal,
        string events,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        const string columns = "owner_id, kind, old_source, old_target, new_source, new_target";
        const int removed = (int)GraphDirectEdgeChangeKind.Removed;
        const int added = (int)GraphDirectEdgeChangeKind.Added;
        if (_binding.Descriptor.IsMultigraph)
        {
            await AppendNamedEventsAsync(journal, events, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (_address is null)
        {
            // WHY: EF Core may write a replaced pair in either order. Its first event decides the old
            // membership, so every removal precedes the additions.
            var changes = EventRows()
                .OrderByDescending(static row => row.Change)
                .ToArray();

            var mapping = _nodes.Components[0].NativeMapping!;

            for (var start = 0; start < changes.Length; start += EventPage)
            {
                var page = changes.AsSpan(start, Math.Min(EventPage, changes.Length - start));
                var parameters = new List<MySqlGraphParameter>(2 * page.Length);
                var rows = new StringBuilder();

                for (var index = 0; index < page.Length; index++)
                {
                    var slot = index.ToString(CultureInfo.InvariantCulture);
                    parameters.Add(new MySqlGraphParameter("s" + slot, mapping, page[index].Source, false));
                    parameters.Add(new MySqlGraphParameter("t" + slot, mapping, page[index].Target, false));
                    rows
                        .Append(
                            index == 0
                                ? string.Empty
                                : ", ")
                        .Append("(CONNECTION_ID(), 'E', ")
                        .Append(
                            page[index].Change is GraphDirectEdgeChangeKind.Removed
                                ? $"@s{slot}, @t{slot}, NULL, NULL)"
                                : $"NULL, NULL, @s{slot}, @t{slot})");
                }

                await _table
                    .ExecuteEventsAsync(
                        $"INSERT INTO {events} ({columns}) VALUES {rows}",
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var retired = changes
                .Where(static row => row.Change is GraphDirectEdgeChangeKind.Removed)
                .SelectMany(static row => new[] { row.Source, row.Target })
                .Distinct()
                .ToArray();

            for (var start = 0; start < retired.Length; start += EventPage)
            {
                var parameters = retired
                    .Skip(start)
                    .Take(EventPage)
                    .Select((key, index) => new MySqlGraphParameter(
                        "k" + index.ToString(CultureInfo.InvariantCulture),
                        mapping,
                        key,
                        false))
                    .ToArray();

                await _table
                    .ExecuteRetiredNodesAsync(
                        journal,
                        string.Join(" UNION ALL ", parameters.Select(key => $"SELECT @{key.Name} AS k")),
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            var address = await MaterializeAsync(cancellationToken)
                .ConfigureAwait(false);

            var sql = $"""
                INSERT INTO {events} ({columns})
                SELECT CONNECTION_ID(), 'E',
                    IF(EffectKind = {removed}, S0, NULL), IF(EffectKind = {removed}, T0, NULL),
                    IF(EffectKind = {added}, S0, NULL), IF(EffectKind = {added}, T0, NULL)
                FROM {address} WHERE EffectKind IN ({removed}, {added})
                ORDER BY EffectKind DESC, `Sequence`
                """;

            await _table
                .ExecuteEventsAsync(sql, null, cancellationToken)
                .ConfigureAwait(false);

            await AppendRetiredNodesAsync(journal, address, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Stages only the named edges whose endpoint pair appeared or disappeared with the save.</summary>
    /// <remarks>
    /// Parallel edges share one endpoint pair. The live edges and the net change give their original number, so an
    /// added or removed edge beside a parallel one is not an event.
    /// </remarks>
    private async Task AppendNamedEventsAsync(
        MySqlGraphJournalLease journal,
        string events,
        CancellationToken cancellationToken
    )
    {
        const int removed = (int)GraphDirectEdgeChangeKind.Removed;
        const int added = (int)GraphDirectEdgeChangeKind.Added;
        var mapping = journal.Definition;
        var graph = _table
            .GraphValues()
            .Single();

        var address = await MaterializeAsync(cancellationToken)
            .ConfigureAwait(false);

        var sql = $"""
            INSERT INTO {events} (owner_id, kind, old_source, old_target, new_source, new_target)
            SELECT CONNECTION_ID(), 'E', IF(live = 0, s, NULL), IF(live = 0, t, NULL),
                IF(live = 0, NULL, s), IF(live = 0, NULL, t)
            FROM (
                SELECT pair.s, pair.t, pair.net, (
                    SELECT COUNT(*) FROM `{mapping.EdgeTable}` AS e FORCE INDEX ({journal.ForwardIndex})
                    WHERE e.`{mapping.EdgeScope}` = {graph} AND e.`{mapping.Source}` = pair.s
                        AND e.`{mapping.Target}` = pair.t
                    LOCK IN SHARE MODE) AS live
                FROM (
                    SELECT MIN(S0) AS s, MIN(T0) AS t, SUM(IF(EffectKind = {added}, 1, -1)) AS net
                    FROM {address} WHERE EffectKind IN ({removed}, {added}) GROUP BY S0, T0
                ) AS pair
            ) AS membership
            WHERE (live = 0 AND net < 0) OR (live > 0 AND live <= net)
            ORDER BY live, s, t
            """;

        await _table
            .ExecuteEventsAsync(sql, null, cancellationToken)
            .ConfigureAwait(false);

        await AppendRetiredNodesAsync(journal, address, cancellationToken)
            .ConfigureAwait(false);
    }

    private Task AppendRetiredNodesAsync(
        MySqlGraphJournalLease journal,
        string address,
        CancellationToken cancellationToken
    ) => _table.ExecuteRetiredNodesAsync(
        journal,
        $"""
        SELECT IF(image.origin, S0, T0) AS k FROM {address}
        CROSS JOIN (SELECT 1 AS origin UNION ALL SELECT 0) AS image
        WHERE EffectKind = {(int)GraphDirectEdgeChangeKind.Removed}
        """,
        [],
        cancellationToken);

    private IEnumerable<(GraphDirectEdgeChangeKind Change, object? Source, object? Target)> EventRows()
    {
        if (_hostRows is { } rows)
        {
            return rows.Pairs.Select(pair => (rows.Change, (object?)pair.Source, (object?)pair.Target));
        }

        return _buffer
            .Where(row => row[1] is GraphDirectEdgeChangeKind.Added or GraphDirectEdgeChangeKind.Removed)
            .Select(row => ((GraphDirectEdgeChangeKind)row[1]!, row[3], row[4]));
    }

    private GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>[] CopyRows()
    {
        var rows = new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>[_buffer.Count];

        for (var index = 0; index < rows.Length; index++)
        {
            if (_buffer[index] is not
                [long operation, GraphDirectEdgeChangeKind change, EdgeKind kind, TNodeKey source, TNodeKey target])
            {
                throw new InvalidOperationException("The direct event does not match the scalar edge mapping.");
            }

            rows[index] = DirectChange(_binding.Graph, operation, change, kind, source, target);
        }

        return rows;
    }

    private static GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> DirectChange(
        GraphReference<TGraphKey> graph,
        long operation,
        GraphDirectEdgeChangeKind change,
        EdgeKind kind,
        TNodeKey source,
        TNodeKey target
    )
    {
        var key = (TEdgeKey)(object)new SimpleEdgeKey<TNodeKey>(source, target, kind);

        return new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
            operation,
            change,
            new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(graph, key, source, target, kind));
    }
}
