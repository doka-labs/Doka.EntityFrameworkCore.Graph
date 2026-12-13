namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one staged selected edge and its hidden native continuation coordinate.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>(
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge,
    long Sequence
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Reads the immutable selection by its stored sequence after closing each native reader.</summary>
    internal static async
        IAsyncEnumerable<GraphRelationalRows<GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>>>
        ReadPagesAsync(
            GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> staged,
            GraphExecutionScope execution,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
    {
        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type.
        var relation = staged.Result<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>();
        var raw = (IQueryable<Dictionary<string, object>>)relation.Raw;
        var row = relation.Selector.Parameters[0];
        var sequence = GraphRelationalProjection.Property(row, staged.RowMetadata.FindProperty(nameof(Sequence))!);
        var constructor = typeof(GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>)
            .GetConstructors()
            .Single();

        var selector = Expression.Lambda<Func<Dictionary<string, object>,
            GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>>>(
            Expression.New(
                constructor,
                relation.Selector.Body,
                sequence),
            row);

        long after = 0;

        while (true)
        {
            execution.Checkpoint(cancellationToken);
            var query = raw

                // WHY: ReadAsync fully materializes this query before the next page advances after.
                // ReSharper disable once AccessToModifiedClosure
                .Where(value => EF.Property<long>(value, nameof(Sequence)) > after)
                .OrderBy(value => EF.Property<long>(value, nameof(Sequence)))
                .Select(selector);

            using var page = await GraphRelationalRows<GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>>
                .ReadAsync(query, execution, 128, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count == 0)
            {
                break;
            }

            // WHY: A smaller last page proves exhaustion, including when a retained-state budget
            // reduced the requested capacity. No additional reader needs to re-scan the frozen prefix.
            yield return page;

            if (page.Count < page.Capacity)
            {
                yield break;
            }

            after = page[^1].Sequence;
        }
    }
}
