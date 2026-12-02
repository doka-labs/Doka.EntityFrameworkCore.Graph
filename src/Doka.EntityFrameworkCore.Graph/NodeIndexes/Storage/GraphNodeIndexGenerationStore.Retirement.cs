namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphNodeIndexGenerationStore<TNodeKey>
    where TNodeKey : notnull
{
    private const int RetirementBatchSize = 32;

    /// <summary>Reads one closed native-order batch; its caller owns the bounded result reservation.</summary>
    internal async ValueTask<List<Guid>> ReadObsoleteGenerationsAsync(
        Guid active,
        int skip,
        int take,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(take, RetirementBatchSize);
        await PrepareReadAsync(cancellationToken)
            .ConfigureAwait(false);

        var query = Scoped(_generations)
            .Where(row => EF.Property<Guid>(row, "Generation") != active)
            .OrderBy(row => EF.Property<Guid>(row, "Generation"))
            .Skip(skip)
            .Take(take)
            .Select(row => EF.Property<Guid>(row, "Generation"));

        var values = new List<Guid>(take);

        // WHY: Borrowed read and demand tokens are identical; keep cancellation explicit without a linked source.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var generation in GraphNodeIndexReadOperation
            .ReadInSessionAsync(
                _session,
                _session.Execution,
                _ => query.AsAsyncEnumerable(),
                static value => value,
                cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            values.Add(generation);
        }

        Validate(cancellationToken);

        return values;
    }

    /// <summary>Reclaims unretained history under the current protected publication and Host transaction.</summary>
    internal async Task PruneObsoleteAsync(
        Func<Guid, bool> retained,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(retained);
        RequireWrite(cancellationToken);
        var active = await ReadActiveAsync(cancellationToken)
            .ConfigureAwait(false);

        if (active is null)
        {
            return;
        }

        var skippedRetained = 0;

        while (true)
        {
            Validate(cancellationToken);

            // WHY: Close each bounded reader before deleting; a small Host budget also bounds its input batch.
            // WHY: The borrowed native adapter also owns one cursor and one current projection during the read.
            var available = _session.Execution.RemainingRetainedRecords;
            var capacity = available is { } remaining
                ? (int)Math.Clamp(remaining - 2, 1, RetirementBatchSize)
                : RetirementBatchSize;

            _session.Execution.Retain(capacity, GraphRetainedRole.ProjectionBatch);
            var reserved = capacity;
            Exception? failure = null;

            try
            {
                var batch = await ReadObsoleteGenerationsAsync(
                        active.Generation,
                        skippedRetained,
                        capacity,
                        cancellationToken)
                    .ConfigureAwait(false);

                _session.Execution.Release(capacity - batch.Count, GraphRetainedRole.ProjectionBatch);
                reserved = batch.Count;

                if (batch.Count is 0)
                {
                    break;
                }

                // WHY: Deleted rows disappear from the next page; only preserved rows advance its native offset.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < batch.Count; index++)
                {
                    Validate(cancellationToken);
                    _session.Execution.AcquireTransition();
                    var generation = batch[index];

                    if (retained(generation))
                    {
                        skippedRetained = checked(skippedRetained + 1);
                    }
                    else
                    {
                        await RemoveGenerationAsync(generation, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                if (batch.Count < capacity)
                {
                    break;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                failure = GraphReadCleanup.Release(
                    _session.Execution,
                    reserved,
                    failure,
                    GraphRetainedRole.ProjectionBatch);

                GraphReadCleanup.Throw(failure);
            }
        }
    }
}
