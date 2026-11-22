namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphNodeIndexProjector<TResult, TEntity, TProjection>
    where TEntity : class
{
    private IQueryable<GraphNodeIndexProjectionRow<TProjection>> Project(
        GraphSourceDescriptor source,
        GraphRelationalNativeGraphDomains? domains,
        List<TResult> batch,
        GraphExecutionScope execution
    )
    {
        var key = source.Key
            ?? throw new GraphMappingException("The current Host source has no complete canonical node key.");

        var root = GraphRelationalSourceQuery.Root(_binding.Host.Context, source, _binding.GraphKey, domains);
        var row = Expression.Parameter(root.ElementType, "currentIndexHost");
        Expression predicate = Expression.Constant(false);
        Expression lowerMask = Expression.Constant(0);
        Expression upperMask = Expression.Constant(0);

        // WHY: A native match mask preserves every input slot, including aliases, without a managed collation guess.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < batch.Count; index++)
        {
            execution.AcquireTransition();
            var values = GraphRelationalProjection.Split(key, _binding.NodeKey(batch[index]));
            var equal = GraphRelationalProjection.EqualComponents(key, row, values);
            predicate = Expression.OrElse(predicate, equal);

            // WHY: Two 16-bit masks keep SQL literals and materializers Int32 across native integer-inference rules.
            var bit = Expression.Condition(equal, Expression.Constant(1 << (index % 16)), Expression.Constant(0));

            if (index < 16)
            {
                lowerMask = Expression.Or(lowerMask, bit);
            }
            else
            {
                upperMask = Expression.Or(upperMask, bit);
            }
        }

        root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(predicate, row));
        Expression entity = row.Type == typeof(TEntity)
            ? row
            : Expression.Convert(row, typeof(TEntity));

        var value = GraphRelationalProjection.Apply(_projection, entity);
        var constructor = typeof(GraphNodeIndexProjectionRow<TProjection>)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single();

        return GraphRelationalSourceQuery.Select<GraphNodeIndexProjectionRow<TProjection>>(
            root,
            Expression.Lambda(Expression.New(constructor, lowerMask, upperMask, value), row));
    }
}

/// <summary>Transfers native reference-match masks and their explicitly requested current projection.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphNodeIndexProjectionRow<TProjection>
{
    internal GraphNodeIndexProjectionRow(
        int lowerMask,
        int upperMask,
        TProjection value
    )
    {
        LowerMask = lowerMask;
        UpperMask = upperMask;
        Value = value;
    }

    internal int LowerMask { get; }
    internal int UpperMask { get; }
    internal TProjection Value { get; }
}
