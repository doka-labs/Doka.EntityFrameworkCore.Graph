namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphCostProofSource
{
    async Task<bool> IGraphCostProofSource.ProveCostsAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        if (GraphRelationalCostProof.Property(_request, source, roles) is not { } cost)
        {
            return false;
        }

        RequireSource(source, roles);
        _session.Validate(cancellationToken);
        await QualifyAsync(source, roles, cancellationToken)
            .ConfigureAwait(false);

        var root = _source.Identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "costEdge");
        var from = _source.Identity.Endpoint(source.SourceKey!, row);
        var to = _source.Identity.Endpoint(source.TargetKey!, row);
        var violations = GraphRelationalCostProof.Violations(
            root,
            row,
            cost,
            (from.Exists, from.Claims),
            (to.Exists, to.Claims),
            _source.Identity.Nodes.Count > 1,
            _source.Identity.Nodes is [var node] && GraphPathLayout.Covers<TNodeKey>(node, source));

        var invalid = await violations
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false);

        _session.Validate(cancellationToken);

        return !invalid;
    }
}
