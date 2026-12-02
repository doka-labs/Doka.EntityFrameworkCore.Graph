namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Uses native full-key admission and one canonical row per discovered identity.</summary>
    private async ValueTask<long> AddDiscoveryBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        long total = 0;

        for (var offset = 0; offset < keys.Length;)
        {
            var capacity = Math.Min(128, keys.Length - offset);

            if (Session.Execution.RemainingRetainedRecords is { } remaining)
            {
                var available = (int)Math.Min(capacity, Math.Max(0, remaining - 1));

                if (available == 0)
                {
                    if (!await AlreadyVisitedAsync(keys.Slice(offset, capacity), cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                    }

                    offset += capacity;

                    continue;
                }

                capacity = available;
            }

            Session.Execution.Retain((long)capacity + 1);
            var pendingBefore = _pendingUnits;
            _pendingUnits += capacity;

            try
            {
                var first = _sequence;
                var columns = string.Join(
                    ", ",
                    Columns()
                        .Select(Quote));

                var mapping = _row.FindProperty("Sequence")!.GetRelationalTypeMapping();

                // WHY: Replay the reference's actual prepared native input and complete-key proof.
                // Unlike the three-role layout, this rowwise candidate needs no Next/Visited copies.
                // Its additional membership round trips are part of the diagnostic comparison.
                await AppendReferenceCandidatesAsync(
                        keys.Slice(offset, capacity),
                        columns,
                        mapping,
                        cancellationToken)
                    .ConfigureAwait(false);

                var until = _sequence;
                var admitted = await Root(VisitedTable)
                    .LongCountAsync(
                        row =>
                            EF.Property<long>(row, "Sequence") > first
                            && EF.Property<long>(row, "Sequence") <= until,
                        cancellationToken)
                    .ConfigureAwait(false);

                Session.Validate(cancellationToken);

                if (admitted < 0
                    || admitted > capacity)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "The canonical workset returned an impossible native discovery count.");
                }

                _visitedCount = checked(_visitedCount + admitted);
                _nextCount = checked(_nextCount + admitted);
                _pendingUnits -= admitted;
                var unused = _pendingUnits - pendingBefore;
                _pendingUnits = pendingBefore;
                Session.Execution.Release(unused);
                total = checked(total + admitted);
            }
            catch
            {
                // WHY: An uncertain native completion keeps its worst-case records reserved to cleanup.
                _failed = true;

                throw;
            }
            finally
            {
                Session.Execution.Release(1);
            }

            offset += capacity;
        }

        return total;
    }
}
