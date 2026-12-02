namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
{
    private sealed class IdentityAdapter
        : GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey>
    {
        private readonly MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> _identity;

        public IdentityAdapter(
            MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> identity
        )
        {
            _identity = identity;
        }

        internal override IReadOnlyList<GraphSourceDescriptor> Nodes => _identity.Nodes;

        internal override IQueryable Root(
            GraphSourceDescriptor source
        ) => _identity.Root(source);

        internal override Expression GraphReference(
            GraphSourceDescriptor source,
            Expression row
        ) => _identity.GraphReference(source, row);

        internal override Expression NodeAdmission(
            GraphSourceDescriptor source,
            Expression row
        ) => _identity.NodeAdmission(source, row);

        internal override Expression? EndpointAdmissionMask(
            GraphSourceDescriptor source,
            Expression row
        ) => _identity.EndpointAdmissionMask(source, row);

        internal override GraphRelationalSetEndpoint Endpoint(
            GraphKeyDescriptor endpoint,
            Expression row
        )
        {
            var projected = _identity.Endpoint(endpoint, row);

            return new GraphRelationalSetEndpoint(
                projected.Key,
                projected.Exists,
                projected.Admitted,
                projected.Claims);
        }

        internal override Expression EdgeAdmission(
            GraphSourceDescriptor source,
            Expression row,
            Expression from,
            Expression to,
            Expression key,
            Expression kind
        ) => _identity.EdgeAdmission(source, row, from, to, key, kind);
    }

    private sealed class AdjacencyAdapter : GraphRelationalSetAdjacency
    {
        private readonly MySqlGraphAdjacencyRead _adjacency;

        public AdjacencyAdapter(
            MySqlGraphAdjacencyRead adjacency
        )
        {
            _adjacency = adjacency;
        }

        internal override Expression IncidentOriginal(
            GraphSourceDescriptor source,
            Expression edge,
            IReadOnlyList<Expression> anchor,
            GraphTraversalDirection direction
        ) => _adjacency.IncidentOriginal(source, edge, anchor, direction);
    }
}
