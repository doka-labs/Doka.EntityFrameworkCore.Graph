namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads three already published, operation-private scalar relations in a single native command.</summary>
internal static class MySqlGraphCombinedEffects
{
    internal static Func<CancellationToken, Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>>>?
        Bind<TGraphKey, TNodeKey, TEdgeKey>(
            MySqlGraphMutationScope scope,
            GraphReference<TGraphKey> graph,
            GraphGroupReceipt receipt,
            string pairs,
            string edges
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (graph is not GraphReference<string> instance)
        {
            return null;
        }

        Task<GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>> ReadCombinedAsync(
            CancellationToken cancellationToken
        ) => ReadAsync(scope, instance, receipt, pairs, edges, cancellationToken);

        var reader = ReadCombinedAsync;

        return reader as Func<CancellationToken, Task<GraphMutationSnapshot<TGraphKey, TNodeKey, TEdgeKey>>>;
    }

    private static async Task<GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>> ReadAsync(
        MySqlGraphMutationScope scope,
        GraphReference<string> graph,
        GraphGroupReceipt receipt,
        string pairs,
        string edges,
        CancellationToken cancellationToken
    )
    {
        scope.RequireEffectBoundary();
        using var observation = scope.BeginNativeScalarObservation(cancellationToken);

        // WHY: Both identifiers come from the temporary workspace owner. Only private tables for
        // this instance qualify. Installed worksets would require separate operation predicates.
        var sql = $"""
            SELECT O0, K0 FROM {pairs} WHERE EffectKind = {(int)GraphDirectEdgeChangeKind.Added} ORDER BY `Sequence`;
            SELECT O0, K0 FROM {pairs} WHERE EffectKind = {(int)GraphDirectEdgeChangeKind.Removed} ORDER BY `Sequence`;
            SELECT EffectOperation, EffectKind, Kind, S0, T0 FROM {edges} ORDER BY `Sequence`
            """;

        var result = await MySqlGraphCommand
            .ReadProtectionAsync(scope.Lease, scope.Execution, sql, [], cancellationToken)
            .ConfigureAwait(false);

        List<GraphReachabilityChange<string, string>> added = [];
        List<GraphReachabilityChange<string, string>> removed = [];
        List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>> direct = [];
        Exception? failure = null;

        try
        {
            if (result.NativeReader is not { FieldCount: 2 } reader)
            {
                throw InvalidResults();
            }

            await ReadPairsAsync(scope, reader, graph, added, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.FieldCount != 2)
            {
                throw InvalidResults();
            }

            await ReadPairsAsync(scope, reader, graph, removed, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.FieldCount != 5)
            {
                throw InvalidResults();
            }

            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                scope.Validate(cancellationToken);
                var kind = (EdgeKind)reader.GetInt32(2);
                var source = reader.GetString(3);
                var target = reader.GetString(4);
                var key = new SimpleEdgeKey<string>(source, target, kind);
                direct.Add(
                    new GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>(
                        reader.GetInt64(0),
                        (GraphDirectEdgeChangeKind)reader.GetInt32(1),
                        new EdgeReference<string, string, SimpleEdgeKey<string>>(graph, key, source, target, kind)));
            }

            if (await reader
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw InvalidResults();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(result.Reader, failure)
                .ConfigureAwait(false));

        scope.Validate(cancellationToken);

        return new GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>(receipt, added, removed, direct);
    }

    private static async Task ReadPairsAsync(
        MySqlGraphMutationScope scope,
        MySqlDataReader reader,
        GraphReference<string> graph,
        List<GraphReachabilityChange<string, string>> rows,
        CancellationToken cancellationToken
    )
    {
        while (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            scope.Validate(cancellationToken);
            rows.Add(
                new GraphReachabilityChange<string, string>(
                    new NodeReference<string, string>(graph, reader.GetString(0)),
                    new NodeReference<string, string>(graph, reader.GetString(1))));
        }
    }

    private static GraphQueryException InvalidResults() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "The combined mutation reader did not return the three requested result sets.");
}
