namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>
{
    internal override Expression IncidentOriginal(
        GraphSourceDescriptor source,
        Expression original,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    )
    {
        _session.Validate(_session.Execution, CancellationToken.None);
        var role = _source.Request.Binding.Descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var arcs = Root(role);
        var arc = Expression.Parameter(arcs.ElementType, "adjacencyArc");
        var endpoint = Endpoint(
            arc,
            role,
            anchor,
            direction is GraphTraversalDirection.Forward
                ? GraphAdjacencyEndpointSide.From
                : GraphAdjacencyEndpointSide.To);

        if (_source.Request.Binding.Descriptor.IsMultigraph)
        {
            // WHY: The nested owner entails this equality, but exposing it on the arc lets
            // its logical-key index avoid an endpoint-population scan for every original.
            endpoint = Expression.AndAlso(
                endpoint,
                GraphRelationalAdjacencyIdentity.LogicalOriginal(
                    Metadata(role),
                    arc,
                    source,
                    original));
        }

        var owner = Original(arc, role, source, original);
        var predicate = Expression.Lambda(Expression.AndAlso(endpoint, owner), arc);

        // WHY: Named arcs have a complete logical-original point predicate. Keep it correlated;
        // pulling it into an endpoint-led semijoin can compare every incident arc per original.
        return _source.Request.Binding.Descriptor.IsMultigraph
            ? GraphRelationalAdjacencyIdentity.HasOriginal(arcs, predicate)
            : GraphRelationalSourceQuery.Any(arcs, predicate);
    }

    private Expression Endpoint(
        Expression arc,
        GraphAdjacencyTableRole role,
        IReadOnlyList<Expression> anchor,
        GraphAdjacencyEndpointSide side
    )
    {
        if (_adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode))
        {
            return CompactEndpoint(arc, role, anchor, side);
        }

        return _adjacency.Declaration.CompactNodes
            ? WitnessEndpoint(arc, anchor, side)
            : InlineEndpoint(arc, role, anchor, side);
    }

    private Expression CompactEndpoint(
        Expression arc,
        GraphAdjacencyTableRole role,
        IReadOnlyList<Expression> anchor,
        GraphAdjacencyEndpointSide side
    )
    {
        var nodes = Root(GraphAdjacencyTableRole.CompactNode);
        var node = Expression.Parameter(nodes.ElementType, "adjacencyNode");
        var match = GraphRelationalProjection.Equal(
            Value(node, GraphAdjacencyTableRole.CompactNode, "Node"),
            Value(
                arc,
                role,
                side is GraphAdjacencyEndpointSide.From
                    ? "FromNode"
                    : "ToNode"));

        for (var index = 0; index < anchor.Count; index++)
        {
            var coordinate = Value(
                node,
                GraphAdjacencyTableRole.CompactNode,
                "N" + index.ToString(CultureInfo.InvariantCulture));

            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    coordinate,
                    anchor[index]));
        }

        return GraphRelationalSourceQuery.Any(nodes, Expression.Lambda(match, node));
    }

    private Expression InlineEndpoint(
        Expression arc,
        GraphAdjacencyTableRole role,
        IReadOnlyList<Expression> anchor,
        GraphAdjacencyEndpointSide side
    )
    {
        Expression match = Expression.Constant(true);
        var prefix = side is GraphAdjacencyEndpointSide.From
            ? "F"
            : "T";

        for (var index = 0; index < anchor.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    Value(arc, role, prefix + index.ToString(CultureInfo.InvariantCulture)),
                    anchor[index]));
        }

        return match;
    }

    private Expression WitnessEndpoint(
        Expression arc,
        IReadOnlyList<Expression> anchor,
        GraphAdjacencyEndpointSide side
    )
    {
        Expression choices = Expression.Constant(false);

        foreach (var endpoint in _adjacency.Endpoints.Where(endpoint => endpoint.Side == side))
        {
            var selected = _source.Request.Binding.Descriptor.Sources.Single(source =>
                source.Path == endpoint.NodeSourcePath);

            // WHY: Use indexed traversal of the source list to compose selected endpoint membership in its frozen
            // source and coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < _source.Identity.Nodes.Count; sourceIndex++)
            {
                var source = _source.Identity.Nodes[sourceIndex];

                if (!GraphRelationalAdjacencyIdentity.SameCanonicalShape(source, selected))
                {
                    continue;
                }

                var nodes = _source.Identity.Root(source);
                var node = Expression.Parameter(nodes.ElementType, "adjacencyPrincipal");
                Expression match = Expression.Constant(true);

                for (var index = 0; index < anchor.Count; index++)
                {
                    var component = source.Key!.Components[index];
                    var value = GraphRelationalProjection.Component(source.Key, index, node);
                    match = Expression.AndAlso(
                        match,
                        component.Literal is not null
                            ? GraphRelationalProjection.EqualLiterals(value, anchor[index])
                            : GraphRelationalProjection.Equal(value, anchor[index]));
                }

                for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
                {
                    var property = GraphRelationalAdjacencyIdentity.PropertyFor(
                        source,
                        endpoint.PrincipalTuple[index].Metadata,
                        endpoint.PrincipalTable);

                    match = Expression.AndAlso(
                        match,
                        GraphRelationalProjection.Equal(
                            GraphRelationalProjection.Property(arc, endpoint.WitnessTuple[index].Metadata),
                            GraphRelationalProjection.Property(node, property)));
                }

                choices = Expression.OrElse(
                    choices,
                    GraphRelationalSourceQuery.Any(nodes, Expression.Lambda(match, node)));
            }
        }

        return choices;
    }

    private Expression Original(
        Expression arc,
        GraphAdjacencyTableRole role,
        GraphSourceDescriptor source,
        Expression original
    )
    {
        if (_source.Request.Binding.Descriptor.IsMultigraph)
        {
            var owners = Root(GraphAdjacencyTableRole.MultiOwner);
            var owner = Expression.Parameter(owners.ElementType, "adjacencyOwner");
            var logical = GraphRelationalProjection.Equal(
                Value(owner, GraphAdjacencyTableRole.MultiOwner, "Kind"),
                Value(arc, role, "Kind"));

            for (var index = 0; index < source.Key!.Components.Count; index++)
            {
                var name = "L" + index.ToString(CultureInfo.InvariantCulture);
                var ownerValue = Value(owner, GraphAdjacencyTableRole.MultiOwner, name);
                logical = Expression.AndAlso(
                    logical,
                    GraphRelationalProjection.Equal(
                        ownerValue,
                        Value(arc, role, name)));

                logical = Expression.AndAlso(
                    logical,
                    GraphRelationalProjection.Equal(
                        ownerValue,
                        GraphRelationalProjection.Component(source.Key, index, original)));
            }

            // WHY: This is a complete logical-owner point proof. Keeping it scalar prevents
            // hashed owner membership from hiding the arc's original-key correlation in a join filter.
            return GraphRelationalAdjacencyIdentity.HasOriginal(
                owners,
                Expression.Lambda(
                    Expression.AndAlso(
                        logical,
                        OriginalWitness(owner, GraphAdjacencyTableRole.MultiOwner, source, original)),
                    owner));
        }

        return OriginalWitness(arc, role, source, original);
    }

    private Expression OriginalWitness(
        Expression owner,
        GraphAdjacencyTableRole role,
        GraphSourceDescriptor source,
        Expression original
    )
    {
        if (_adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal))
        {
            var originals = Root(GraphAdjacencyTableRole.CompactOriginal);
            var map = Expression.Parameter(originals.ElementType, "adjacencyOriginalMap");
            var match = Expression.AndAlso(
                GraphRelationalProjection.Equal(
                    Value(map, GraphAdjacencyTableRole.CompactOriginal, "Original"),
                    Value(owner, role, "Original")),
                Witness(map, source, original));

            return GraphRelationalSourceQuery.Any(originals, Expression.Lambda(match, map));
        }

        return Witness(owner, source, original);
    }

    private Expression Witness(
        Expression stored,
        GraphSourceDescriptor source,
        Expression original
    )
    {
        var decoder = _adjacency.Originals.Single(item => item.SourcePaths.Contains(source.Path));
        Expression match = Expression.Constant(true);

        for (var index = 0; index < decoder.ScopedPrincipalTuple.Count; index++)
        {
            var property = GraphRelationalAdjacencyIdentity.PropertyFor(
                source,
                decoder.ScopedPrincipalTuple[index].Metadata,
                decoder.PrincipalTable);

            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(stored, decoder.WitnessTuple[index].Metadata),
                    GraphRelationalProjection.Property(original, property)));
        }

        return match;
    }

    private IQueryable Root(
        GraphAdjacencyTableRole role,
        bool withGeneration = true
    )
    {
        var entity = Metadata(role);
        var root = GraphRelationalSourceQuery.Root(_session.Context, entity);
        var row = Expression.Parameter(root.ElementType, "adjacencyScope");
        var key = _source.Request.Binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        Expression scope = Expression.Constant(true);

        if (key is null)
        {
            scope = GraphRelationalProjection.Equal(Value(row, role, "ScopeSlot"), Expression.Constant((byte)1));
        }
        else
        {
            var parts = GraphRelationalProjection.Split(key, _source.Request.Binding.Graph.Key);

            for (var index = 0; index < parts.Length; index++)
            {
                var coordinate = Value(row, role, "S" + index.ToString(CultureInfo.InvariantCulture));
                scope = Expression.AndAlso(
                    scope,
                    GraphRelationalProjection.Equal(
                        coordinate,
                        GraphRelationalProjection.Parameter(parts[index], coordinate.Type)));
            }
        }

        if (withGeneration)
        {
            scope = Expression.AndAlso(
                scope,
                GraphRelationalProjection.Equal(Value(row, role, "Generation"), Expression.Constant(_generation)));
        }

        return GraphRelationalSourceQuery.Where(root, Expression.Lambda(scope, row));
    }
}
