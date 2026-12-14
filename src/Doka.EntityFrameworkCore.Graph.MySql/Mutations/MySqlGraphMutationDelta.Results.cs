namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationDelta<TGraphKey, TNodeKey, TEdgeKey>
{
    private GraphReachabilityChange<TGraphKey, TNodeKey>[]? Pairs(
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> relation,
        GraphDirectEdgeChangeKind direction
    )
    {
        if (_request.TargetPredicate is not null)
        {
            return null;
        }

        if (direction == GraphDirectEdgeChangeKind.Added
            ? relation.NoAdditions
            : relation.NoRemovals)
        {
            return [];
        }

        if (relation.PairProjectionReceipt?.Rows is not { } rows)
        {
            return null;
        }

        var count = 0;
        foreach (var row in rows)
        {
            if (row.Side == (int)direction)
            {
                count++;
            }
        }

        var result = new GraphReachabilityChange<TGraphKey, TNodeKey>[count];
        var index = 0;

        foreach (var row in rows)
        {
            if (row.Side == (int)direction)
            {
                // WHY: CanReadPairs proves the native scalar domains before requesting this result.
                result[index++] = new GraphReachabilityChange<TGraphKey, TNodeKey>(
                    new NodeReference<TGraphKey, TNodeKey>(_binding.Graph, (TNodeKey)(object)row.Source),
                    new NodeReference<TGraphKey, TNodeKey>(_binding.Graph, (TNodeKey)(object)row.Target));
            }
        }

        return result;
    }

    private GraphQueryRelation<GraphReachabilityChange<TGraphKey, TNodeKey>> Difference(
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> selected,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> excluded,
        bool added
    )
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "pair");
        var graph = MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.BuildGraphReference(
            _binding.Graph,
            row,
            selected.RowMetadata,
            MySqlGraphWorksetModelPolicy.GraphKey(_binding.Descriptor));

        var source = Expression.New(
            typeof(NodeReference<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(),
            graph,
            selected.BuildKey("O", row));

        var target = Expression.New(
            typeof(NodeReference<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(),
            graph,
            selected.BuildKey("K", row));

        var output = Expression.New(
            typeof(GraphReachabilityChange<TGraphKey, TNodeKey>)
                .GetConstructors()
                .Single(constructor => constructor.GetParameters()
                        .Length
                    == 2),
            source,
            target);

        var selector = Expression.Lambda<Func<Dictionary<string, object>,
            GraphReachabilityChange<TGraphKey, TNodeKey>>>(output, row);

        var kind = added
            ? GraphDirectEdgeChangeKind.Added
            : GraphDirectEdgeChangeKind.Removed;

        var input = selected.IsPairedDelta
            ? selected.Query.Where(pair => EF.Property<GraphDirectEdgeChangeKind>(pair, "EffectKind") == kind)
            : selected.ExceptPairs(excluded);

        var relation = selected.CreateRelation(selector, input: input);

        if (_request.TargetPredicate is { } predicate)
        {
            var change = Expression.Parameter(typeof(GraphReachabilityChange<TGraphKey, TNodeKey>), "change");
            var body = GraphQueryExpression.Replace(
                predicate.Body,
                predicate.Parameters[0],
                Expression.Property(change, nameof(GraphReachabilityChange<,>.Target)));

            relation = relation.Where(
                Expression.Lambda<Func<GraphReachabilityChange<TGraphKey, TNodeKey>, bool>>(
                    body,
                    change));
        }

        return relation;
    }
}
