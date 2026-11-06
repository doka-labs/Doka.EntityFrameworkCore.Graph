namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies an existence-only specialization before opening its exact native source.</summary>
internal abstract class GraphQueryExistential<TResult>
{
    internal abstract GraphQueryExistential<TResult>? Where(
        Expression<Func<TResult, bool>> predicate
    );

    internal abstract ValueTask<GraphQueryRelation<TResult>?> TryOpenAsync(
        LambdaExpression correlation,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    );
}

/// <summary>Reverses one shared target population when the consumer observes only reachable origins.</summary>
/// <remarks>Target-specific output conditions become anchor selection, never traversal conditions.</remarks>
internal sealed class GraphConnectionExistential<TGraphKey, TNodeKey, TEdgeKey>
    : GraphQueryExistential<GraphConnectionPair<TGraphKey, TNodeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> _targets;

    internal GraphConnectionExistential(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>>? targets = null
    )
    {
        _request = request;
        _targets = targets ?? (_ => true);
    }

    internal override GraphQueryExistential<GraphConnectionPair<TGraphKey, TNodeKey>>? Where(
        Expression<Func<GraphConnectionPair<TGraphKey, TNodeKey>, bool>> predicate
    )
    {
        var node = Expression.Parameter(typeof(NodeReference<TGraphKey, TNodeKey>), "target");
        var rewrite = new EndpointRewrite(
            predicate.Parameters[0],
            node,
            nameof(GraphConnectionPair<TGraphKey, TNodeKey>.Target));

        var body = rewrite.Visit(predicate.Body)!;

        if (rewrite.Unqualified)
        {
            return null;
        }

        var existing = GraphQueryExpression.Replace(_targets.Body, _targets.Parameters[0], node);
        var targets = Expression.Lambda<Func<NodeReference<TGraphKey, TNodeKey>, bool>>(
            Expression.AndAlso(existing, body),
            node);

        return new GraphConnectionExistential<TGraphKey, TNodeKey, TEdgeKey>(_request, targets);
    }

    internal override async ValueTask<GraphQueryRelation<GraphConnectionPair<TGraphKey, TNodeKey>>?> TryOpenAsync(
        LambdaExpression correlation,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        if (_request.Kind is not GraphSetKind.Connections
            || _request.Direction is not GraphTraversalDirection.Forward
            || _request.Binding.Options.Algorithms?.ExistentialStrategy is not GraphExistentialStrategy.CommonReverse
            || correlation.Parameters.Count != 2)
        {
            return null;
        }

        var node = Expression.Parameter(typeof(NodeReference<TGraphKey, TNodeKey>), "origin");
        var rewrite = new EndpointRewrite(
            correlation.Parameters[1],
            node,
            nameof(GraphConnectionPair<TGraphKey, TNodeKey>.Source));

        _ = rewrite.Visit(correlation.Body);

        if (rewrite.Unqualified)
        {
            return null;
        }

        // WHY: Excluding self pairs must happen per target before the union. Removing every seed
        // after the union would incorrectly lose a seed that is reachable from another target.
        var reverse = new GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey>(
            _request.Binding,
            GraphSetKind.Reachable,
            [],
            _targets,
            _request.IncludeAnchor,
            _request.ExplicitStructural,
            _request.NodePredicates,
            _request.EdgePredicates,
            _request.NodeDataPredicates,
            _request.EdgeDataPredicates,
            GraphTraversalDirection.Reverse,
            _request.AsOfUtc,
            commonExistential: true);

        var reached = await _request
            .Binding
            .ResolveExecutor()
            .OpenSetAsync<TGraphKey, TNodeKey, TEdgeKey, NodeReference<TGraphKey, TNodeKey>>(
                reverse,
                context,
                cancellationToken)
            .ConfigureAwait(false);

        if (_request.AnchorPredicate is Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> origins)
        {
            reached = reached.Where(origins);
        }

        // WHY: Qualification proves the existence consumer observes Source only. Keeping the usual
        // pair carrier avoids a second correlation translator; its unobserved fields are not witnesses.
        return reached.Select(origin => new GraphConnectionPair<TGraphKey, TNodeKey>(origin, origin, false));
    }

    /// <summary>Rejects any access to the pair except the explicitly permitted complete endpoint.</summary>
    private sealed class EndpointRewrite
        : ExpressionVisitor
    {
        private readonly Expression _endpoint;
        private readonly string _name;
        private readonly ParameterExpression _pair;

        public EndpointRewrite(
            ParameterExpression pair,
            Expression endpoint,
            string name
        )
        {
            _pair = pair;
            _endpoint = endpoint;
            _name = name;
        }

        internal bool Unqualified { get; private set; }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (ReferenceEquals(node.Expression, _pair)
                && node.Member.Name == _name)
            {
                return _endpoint;
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        )
        {
            if (ReferenceEquals(node, _pair))
            {
                Unqualified = true;
            }

            return node;
        }
    }
}
