namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
{
    private void AddGraphMembers(
        Dictionary<string, Expression> members,
        GraphSourceDescriptor source,
        Expression row
    )
    {
        members["Graph"] = GraphReference(source, row);
        members["Graph.Key"] = source.GraphKey is { } key
            ? GraphRelationalProjection.ReadKey(key, row)
            : GraphRelationalProjection.Parameter(_request.Binding.Graph.Key, typeof(TGraphKey));

        if (source.GraphKey is not { } scope)
        {
            return;
        }

        foreach (var component in scope.Components.Where(component => component.Path.Count != 0))
        {
            members["Graph.Key." + string.Join(".", component.Path)] =
                GraphRelationalProjection.Component(component, row);
        }
    }

    internal Expression NodeAdmission(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        var result = _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true);

        if (_request.MembershipOnly)
        {
            return result;
        }

        var members = Members(source.Key!, row, "Key");
        AddGraphMembers(members, source, row);

        // WHY: Apply node predicates by index in their configured order while preserving the expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.NodePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                GraphRelationalProjection.ReferencePredicate(
                    _request.NodePredicates[index],
                    typeof(NodeReference<TGraphKey, TNodeKey>),
                    members));
        }

        return Expression.AndAlso(result, DataAdmission(source, row, _request.NodeDataPredicates));
    }

    internal Expression EdgeAdmission(
        GraphSourceDescriptor source,
        Expression row,
        Expression sourceKey,
        Expression targetKey,
        Expression edgeKey,
        Expression kind
    )
    {
        if (_request.EdgePredicates.Count == 0
            && _request.EdgeDataPredicates.Count == 0)
        {
            return _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true);
        }

        var admitted = Expression.Parameter(source.Metadata.ClrType, "admittedEdge");
        var predicate = EdgePredicate(
            source,
            admitted,
            GraphRelationalProjection.Replace(sourceKey, row, admitted),
            GraphRelationalProjection.Replace(targetKey, row, admitted),
            GraphRelationalProjection.Replace(edgeKey, row, admitted),
            GraphRelationalProjection.Replace(kind, row, admitted));

        predicate = Expression.AndAlso(SameLocator(source, row, admitted), predicate);

        // WHY: A boolean in EF's final Select can be evaluated in process. Putting
        // user admission in Any's predicate requires native WHERE translation instead.
        var native = GraphRelationalSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));

        return Expression.AndAlso(native, _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true));
    }

    private Expression ServerNodeAdmission(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (_temporalAdmission is null
            && (_request.MembershipOnly
                || (_request.NodePredicates.Count == 0 && _request.NodeDataPredicates.Count == 0)))
        {
            return Expression.Constant(true);
        }

        var admitted = Expression.Parameter(source.Metadata.ClrType, "admittedNode");
        var predicate = Expression.AndAlso(SameLocator(source, row, admitted), NodeAdmission(source, admitted));

        return GraphRelationalSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));
    }

    private static Expression SameLocator(
        GraphSourceDescriptor source,
        Expression outer,
        Expression inner
    )
    {
        var locator = GraphRelationalSourceQuery.Locator(source);
        Expression predicate = Expression.Constant(true);

        // WHY: Build left-associated equality over aligned physical locator coordinates.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(outer, locator[index]),
                    GraphRelationalProjection.Property(inner, locator[index])));
        }

        return predicate;
    }

    private BinaryExpression EdgePredicate(
        GraphSourceDescriptor source,
        Expression row,
        Expression sourceKey,
        Expression targetKey,
        Expression edgeKey,
        Expression kind
    )
    {
        var members = new Dictionary<string, Expression>(StringComparer.Ordinal)
        {
            ["Source"] = sourceKey,
            ["Target"] = targetKey,
            ["Key"] = edgeKey,
            ["Kind"] = kind,
        };

        AddGraphMembers(members, source, row);

        if (!_request.Binding.Descriptor.IsMultigraph)
        {
            members["Key.First"] = sourceKey;
            members["Key.Second"] = targetKey;
            members["Key.Kind"] = kind;
        }

        AddCoordinates(source.SourceKey!, sourceKey, "Source", "Key.First");
        AddCoordinates(source.TargetKey!, targetKey, "Target", "Key.Second");

        Expression result = Expression.Constant(true);

        // WHY: Apply edge predicates by index in their configured order while preserving the expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.EdgePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                GraphRelationalProjection.ReferencePredicate(
                    _request.EdgePredicates[index],
                    typeof(EdgeReference<TGraphKey, TNodeKey, TEdgeKey>),
                    members));
        }

        return Expression.AndAlso(result, DataAdmission(source, row, _request.EdgeDataPredicates));

        void AddCoordinates(
            GraphKeyDescriptor key,
            Expression value,
            string prefix,
            string simplePrefix
        )
        {
            foreach (var component in key.Components.Where(component => component.Path.Count > 0))
            {
                var path = string.Join(".", component.Path);
                var scalar = GraphKeyExpressionShape.ReadComponent(value, component.Path);
                members[prefix + "." + path] = scalar;

                if (!_request.Binding.Descriptor.IsMultigraph)
                {
                    members[simplePrefix + "." + path] = scalar;
                }
            }
        }
    }
}
