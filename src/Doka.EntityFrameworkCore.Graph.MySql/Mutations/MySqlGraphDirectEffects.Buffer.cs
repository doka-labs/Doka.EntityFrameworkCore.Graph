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
