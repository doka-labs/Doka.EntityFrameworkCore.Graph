namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    internal sealed partial class HostBatch
    {
        /// <summary>Protects insertion gaps under a retained header without scanning unrelated originals.</summary>
        internal async Task ProtectAsync(
            GraphHostMutationPlan plan,
            CancellationToken cancellationToken
        )
        {
            if (_population is null)
            {
                // WHY: The direct layout already holds both full physical ranges, including their gaps.
                return;
            }

            var domain = _edges.Column(_edgeGraph, "dg_original");
            var first = _edges.Column(_from, "dg_original");
            var second = _edges.Column(_to, "dg_original");

            for (var start = 0; start < EdgeCount;)
            {
                var count = Math.Min(GraphAdjacencyMaintenance.OnlineBatchSize, EdgeCount - start);
                var parameters = new List<MySqlGraphParameter>(1 + count * 2)
                {
                    new("graph", _edgeGraph.GetRelationalTypeMapping(), _graph, false),
                };

                var offset = start;
                var selection = _population.PageSelection(
                    count,
                    (index, property) =>
                    {
                        var value = EdgeAt(plan, offset + index)
                            .Value(property, original: false);

                        var name = "k" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                        parameters.Add(
                            new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), value, false));

                        return "@" + name;
                    });

                var sql = $$"""
                    SELECT 1 FROM {{_edges.Address}} AS dg_original FORCE INDEX (PRIMARY)
                    WHERE {{domain}} = @graph {{selection}}
                    ORDER BY {{first}}, {{second}} LOCK IN SHARE MODE
                    """;

                await ProtectPageAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                start += count;
            }
        }

        /// <summary>Retains locking reads through the Host transaction, including insertion gaps.</summary>
        private async Task ProtectPageAsync(
            string sql,
            List<MySqlGraphParameter> parameters,
            CancellationToken cancellationToken,
            bool requireEmpty = false
        )
        {
            var frame = _owner.Frame;
            _owner.Validate();
            using var observation = frame.BeginNativeScalarObservation(cancellationToken);
            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                var dispatched = await MySqlGraphCommand
                    .ReadProtectionAsync(frame.Lease, frame.Execution, sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var native = dispatched.NativeReader ?? throw Invariant("A Host batch has no native producer.");

                // WHY: Let the admitted EF insert report its own duplicate-key failure. The point
                // algorithm also protects existing rows without changing the Host exception contract.
                while (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (requireEmpty)
                    {
                        throw Invariant("The actual Host save did not persist its closed selected mapped effect.");
                    }

                    frame.Execution.AcquireTransition();
                }

                if (await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A Host lock returned an additional result set.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(frame.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            observation.RequireScalarCurrent(frame, cancellationToken);
            _owner.Validate();
        }

        /// <summary>Publishes verified addresses in each complete generation with native readback.</summary>
        internal async Task PublishAdjacencyAsync(
            GraphHostMutationPlan plan,
            GraphHostProofSaveAttempt attempt,
            CancellationToken cancellationToken
        )
        {
            if (_population is null)
            {
                return;
            }

            var generations = _owner.GenerationState.Generations;

            // WHY: The retained generation order is fixed by the locked header throughout this save.
            // The indexable generation list follows the loop rule for collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var generation = 0; generation < generations.Count; generation++)
            {
                for (var start = 0; start < EdgeCount;)
                {
                    var count = Math.Min(GraphAdjacencyMaintenance.OnlineBatchSize, EdgeCount - start);
                    var offset = start;
                    await MySqlGraphSetPopulation
                        .InsertPageAsync(
                            _owner,
                            _population,
                            generations[generation],
                            count,
                            (index, property) => EdgeAt(plan, offset + index)
                                .FinalValue(property, attempt),
                            cancellationToken)
                        .ConfigureAwait(false);

                    start += count;
                }
            }
        }
    }
}
