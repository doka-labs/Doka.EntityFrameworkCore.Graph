namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Coordinates bounded database frontiers using the existing reference and budget contracts.</summary>
internal static class GraphRelationalReachability
{
    private const int PortionSize = 128;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async ValueTask<GraphReachabilityExploration> RunAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphExecutionScope execution,
        Func<CancellationToken, ValueTask<GraphWorkset<TNodeKey>>> createWorkset,
        Func<GraphWorkset<TNodeKey>, GraphWorksetPortion<TNodeKey>, IGraphEdgeCursor<TNodeKey, TEdgeKey>> openEdges,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphWorkset<TNodeKey>? workset = null;
        GraphWorksetPortion<TNodeKey>? portion = null;
        IGraphEdgeCursor<TNodeKey, TEdgeKey>? cursor = null;
        GraphEdgeBatch<TNodeKey, TEdgeKey>? batch = null;
        var cursorReserved = false;
        var cleanupFailed = false;
        bool? answer = null;
        Exception? failure = null;

        try
        {
            execution.Checkpoint(cancellationToken);
            var start = await source
                .InspectNodeAsync(request.Source, execution, cancellationToken)
                .ConfigureAwait(false);

            Require(start);
            var target = await source
                .InspectNodeAsync(request.Target, execution, cancellationToken)
                .ConfigureAwait(false);

            Require(target);
            execution.Checkpoint(cancellationToken);

            answer = TrivialAnswer(start, target, source.NodeComparer);

            if (answer is null)
            {
                workset = await createWorkset(cancellationToken)
                    .ConfigureAwait(false);

                await workset
                    .SeedAsync(start.CanonicalKey, cancellationToken)
                    .ConfigureAwait(false);

                while (answer is null)
                {
                    long added = 0;

                    while (answer is null)
                    {
                        portion = await workset
                            .ReadCurrentAsync(PortionSize, cancellationToken)
                            .ConfigureAwait(false);

                        if (portion is null)
                        {
                            break;
                        }

                        execution.Retain(1);
                        cursorReserved = true;
                        cursor = openEdges(workset, portion);

                        while ((batch = await cursor
                            .ReadAsync(cancellationToken)
                            .ConfigureAwait(false)) is not null)
                        {
                            execution.Checkpoint(cancellationToken);

                            // WHY: A proved target needs no new frontier or collector ownership.
                            if (ContainsTarget(batch, target.CanonicalKey, source.NodeComparer))
                            {
                                answer = true;
                                break;
                            }

                            var keys = Collect(batch, execution);
                            var finished = batch;
                            batch = null;

                            try
                            {
                                try
                                {
                                    finished.Dispose();
                                }
                                catch
                                {
                                    cleanupFailed = true;

                                    throw;
                                }

                                if (keys is not null)
                                {
                                    var count = await workset
                                        .AddNextBatchAsync(keys, cancellationToken)
                                        .ConfigureAwait(false);

                                    added = checked(added + RequireDiscoveryCount(count, keys.Length));
                                }
                            }
                            catch (Exception primary)
                            {
                                var released = ReleaseKeys(keys, execution, primary);
                                cleanupFailed |= !ReferenceEquals(released, primary);
                                GraphReadCleanup.Throw(released);

                                throw;
                            }

                            var keyFailure = ReleaseKeys(keys, execution, null);
                            cleanupFailed |= keyFailure is not null;
                            GraphReadCleanup.Throw(keyFailure);
                        }

                        var completedCursor = cursor;
                        cursor = null;
                        var cursorFailure = await GraphReadCleanup
                            .CaptureAsync(completedCursor, null)
                            .ConfigureAwait(false);

                        cursorReserved = false;
                        cursorFailure = GraphReadCleanup.Release(execution, 1, cursorFailure);
                        var completedBatch = batch;
                        batch = null;
                        cursorFailure = GraphReadCleanup.Capture(completedBatch, cursorFailure);
                        var completedPortion = portion;
                        portion = null;
                        cursorFailure = GraphReadCleanup.Capture(completedPortion, cursorFailure);
                        cleanupFailed |= cursorFailure is not null;
                        GraphReadCleanup.Throw(cursorFailure);
                    }

                    if (answer is not null)
                    {
                        break;
                    }

                    var more = await workset
                        .AdvanceAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (more != (added != 0))
                    {
                        throw new InvalidOperationException("The workset frontier changed outside this operation.");
                    }

                    if (!more)
                    {
                        answer = false;
                    }
                }
            }

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var beforeCleanup = failure;
        failure = GraphReadCleanup.Capture(batch, failure);
        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        if (cursorReserved)
        {
            failure = GraphReadCleanup.Release(execution, 1, failure);
        }

        failure = GraphReadCleanup.Capture(portion, failure);
        failure = await GraphReadCleanup
            .CaptureAsync(workset, failure)
            .ConfigureAwait(false);

        cleanupFailed |= !ReferenceEquals(failure, beforeCleanup);

        return Finish(execution, request.Exploratory, failure, cleanupFailed, answer, cancellationToken);
    }

    private static bool? TrivialAnswer<TNodeKey>(
        GraphNodeInspection<TNodeKey> start,
        GraphNodeInspection<TNodeKey> target,
        IEqualityComparer<TNodeKey> comparer
    )
        where TNodeKey : notnull
    {
        if (!start.IsAdmitted
            || !target.IsAdmitted)
        {
            return false;
        }

        return comparer.Equals(start.CanonicalKey, target.CanonicalKey)
            ? true
            : null;
    }

    private static long RequireDiscoveryCount(
        long count,

        // WHY: A workset cannot discover more nodes than were offered to it.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int offered
    )
    {
        if (count < 0
            || count > offered)
        {
            throw new InvalidOperationException("A workset returned an invalid discovery count.");
        }

        return count;
    }

    /// <summary>Applies the exploratory budget-stop contract or rethrows the remaining failure.</summary>
    private static GraphReachabilityExploration Finish(
        GraphExecutionScope execution,
        bool exploratory,
        Exception? failure,
        bool cleanupFailed,
        bool? answer,
        CancellationToken cancellationToken
    )
    {
        if (failure is null)
        {
            try
            {
                execution.Checkpoint(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        if (failure is GraphBudgetExceededException budget
            && execution.IsEligibleBudgetStop(budget)
            && exploratory
            && !cleanupFailed)
        {
            return new GraphReachabilityExploration(null, budget.StopReason);
        }

        GraphReadCleanup.Throw(failure);

        return new GraphReachabilityExploration(answer, GraphStopReason.Completed);
    }

    private static void Require<TNodeKey>(
        GraphNodeInspection<TNodeKey> inspection
    )
        where TNodeKey : notnull
    {
        if (!inspection.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required node is absent from the qualified graph population.");
        }
    }

    private static bool ContainsTarget<TNodeKey, TEdgeKey>(
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        TNodeKey target,
        IEqualityComparer<TNodeKey> comparer
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        for (var index = 0; index < batch.Count; index++)
        {
            ref readonly var arc = ref batch[index];

            if (!arc.ExaminationAlreadyCharged)
            {
                throw new InvalidOperationException("A frontier cursor returned an uncharged native transition.");
            }

            // WHY: A recursive pattern copies the complete generic arc (verified Release IL ldobj);
            // direct readonly getters keep this hot-path check on the borrowed arc.
            // ReSharper disable once MergeIntoPattern
            if (arc.IsNodeAdmitted
                && arc.IsEdgeAdmitted
                && comparer.Equals(arc.Neighbor, target))
            {
                return true;
            }
        }

        return false;
    }

    private static TNodeKey[]? Collect<TNodeKey, TEdgeKey>(
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        GraphExecutionScope execution
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var count = 0;

        for (var index = 0; index < batch.Count; index++)
        {
            if (batch[index].IsNodeAdmitted
                && batch[index].IsEdgeAdmitted)
            {
                count++;
            }
        }

        if (count == 0)
        {
            return null;
        }

        execution.Retain((long)count + 1);

        try
        {
            var keys = new TNodeKey[count];
            var destination = 0;

            for (var index = 0; index < batch.Count; index++)
            {
                ref readonly var arc = ref batch[index];

                // WHY: A recursive pattern copies the complete generic arc (verified Release IL ldobj);
                // direct readonly getters keep this hot-path check on the borrowed arc.
                // ReSharper disable once MergeIntoPattern
                if (arc.IsNodeAdmitted
                    && arc.IsEdgeAdmitted)
                {
                    keys[destination++] = arc.Neighbor;
                }
            }

            return keys;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, (long)count + 1, primary));

            throw;
        }
    }

    private static Exception? ReleaseKeys<TNodeKey>(
        TNodeKey[]? keys,
        GraphExecutionScope execution,
        Exception? failure
    )
    {
        if (keys is null)
        {
            return failure;
        }

        Array.Clear(keys);

        return GraphReadCleanup.Release(execution, (long)keys.Length + 1, failure);
    }
}
