namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Closes each bounded native cursor before Host projection commands borrow the same session.</summary>
    private async IAsyncEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ReadInSessionAsync(
        Selection selection,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Validate();
        session.Validate(execution, cancellationToken);
        var store = Store(session);
        await store
            .RequireGenerationAsync(Generation, cancellationToken)
            .ConfigureAwait(false);

        ReadOnlyMemory<object?>? previousKey = null;
        long? previousOrdinal = null;

        execution.Retain(1, GraphRetainedRole.BoundarySummary);

        try
        {
            while (true)
            {
                Validate();
                session.Validate(execution, cancellationToken);
                var capacity = execution.RemainingRetainedRecords is { } remaining
                    ? (int)Math.Clamp(remaining / 2, 1, 32)
                    : 32;

                execution.Retain(capacity, GraphRetainedRole.ProjectionRow);
                List<Dictionary<string, object>>? rows = null;

                try
                {
                    var query = Select(store, selection);

                    if (previousKey is { } key
                        && previousOrdinal is { } ordinal)
                    {
                        var row = Expression.Parameter(typeof(Dictionary<string, object>), "indexProjectionResume");
                        query = query.Where(
                            Expression.Lambda<Func<Dictionary<string, object>, bool>>(
                                Boundary(row, key.Span, !selection.Reverse, false, ordinal),
                                row));
                    }

                    rows = await ReadBoundedRowsAsync(query, capacity, session, execution, cancellationToken)
                        .ConfigureAwait(false);

                    if (rows.Count is 0)
                    {
                        yield break;
                    }

                    // WHY: Capture the native complete-order fence before yielding any row from this closed batch.
                    var last = store.CaptureNode(rows[^1]);
                    previousKey = last.SortValues;
                    previousOrdinal = last.Ordinal;

                    // WHY: Preserve the native batch order while each output keeps its detached typed sort key.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < rows.Count; index++)
                    {
                        Validate();
                        session.Validate(execution, cancellationToken);
                        execution.AcquireTransition();
                        yield return Entry(store.CaptureNode(rows[index]));
                    }

                    if (rows.Count < capacity)
                    {
                        yield break;
                    }
                }
                finally
                {
                    rows?.Clear();
                    execution.Release(capacity, GraphRetainedRole.ProjectionRow);
                }
            }
        }
        finally
        {
            // WHY: A disposed async iterator may remain referenced; release its last captured key buffer immediately.
            // ReSharper disable once RedundantAssignment
            previousKey = null;
            execution.Release(1, GraphRetainedRole.BoundarySummary);
        }
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static async Task<List<Dictionary<string, object>>> ReadBoundedRowsAsync(
        IQueryable<Dictionary<string, object>> query,
        int capacity,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var rows = new List<Dictionary<string, object>>(capacity);

        try
        {
            var reader = GraphNodeIndexReadOperation.ReadInSessionAsync(
                session,
                execution,
                _ => query
                    .Take(capacity)
                    .AsAsyncEnumerable(),
                static row => row,
                cancellationToken);

            // WHY: Take bounds the preallocated buffer; cursor cleanup completes before outer Host projection SQL.
            // The consumer token stays explicit even though the borrowed cursor already captures the same token.
            // ReSharper disable once RedundantWithCancellation
            await foreach (var row in reader
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                rows.Add(row);
            }

            return rows;
        }
        catch
        {
            rows.Clear();
            throw;
        }
    }
}
