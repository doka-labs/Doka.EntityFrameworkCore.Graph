namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>
{
    internal Expression Predicate(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (_intervals.TryGetValue(source, out var interval))
        {
            return interval.Admitted(row);
        }

        if (!_restricted.Contains(source))
        {
            return Expression.Constant(true);
        }

        var edge = source.Kind is GraphSourceKind.Edge;
        var root = _tables.Root(
            edge
                ? _edges
                : _nodes
                ?? throw new InvalidOperationException("Restricted nodes have no admission table."));

        var admitted = Expression.Parameter(root.ElementType, "temporallyAdmitted");
        Expression predicate;

        if (!edge)
        {
            predicate = EqualKey(source.Key!, row, _nodeKey, admitted, "K");
        }
        else if (_edgeKey is { } edgeKey)
        {
            predicate = EqualKey(source.Key!, row, edgeKey, admitted, "E");
        }
        else
        {
            var from = _source.Identity.Endpoint(source.SourceKey!, row)
                .Key;

            var to = _source.Identity.Endpoint(source.TargetKey!, row)
                .Key;

            var kind = MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
            var forward = Expression.AndAlso(EqualValue(from, admitted, "S"), EqualValue(to, admitted, "T"));
            var reverse = Expression.AndAlso(EqualValue(from, admitted, "T"), EqualValue(to, admitted, "S"));
            predicate = Expression.AndAlso(
                MySqlGraphProjection.Equal(kind, Field(admitted, "Kind")),
                Expression.OrElse(
                    forward,
                    Expression.AndAlso(
                        Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected)),
                        reverse)));
        }

        return MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, admitted));
    }

    /// <summary>Reads both endpoint flags from one physical admission relation in the native statement.</summary>
    internal Expression EndpointMask(
        GraphSourceDescriptor edge,
        Expression row,
        Expression from,
        Expression to
    )
    {
        Expression selected = Expression.Constant(0);

        if (_nodes is not null)
        {
            var root = _tables.Root(_nodes);
            var admitted = Expression.Parameter(root.ElementType, "pairAdmission");
            selected = MySqlGraphTemporalAdmissionQuery.PairMask(
                root,
                admitted,
                EqualValue(from, admitted, "K"),
                EqualValue(to, admitted, "K"));
        }

        var restrictedFrom = Business(edge.SourceKey!, true);
        var restrictedTo = Business(edge.TargetKey!, true);
        var unrestrictedFrom = Business(edge.SourceKey!, false);
        var unrestrictedTo = Business(edge.TargetKey!, false);

        // WHY: An unrestricted alias must satisfy its own ordinary conditions; another alias cannot lend them.
        return MySqlGraphTemporalAdmissionQuery.Combine(
            selected,
            restrictedFrom,
            restrictedTo,
            unrestrictedFrom,
            unrestrictedTo);

        Expression Business(
            GraphKeyDescriptor endpoint,
            bool restricted
        ) => _source.Identity.Endpoint(
                endpoint,
                row,
                false,
                source => _restricted.Contains(source) == restricted)
            .Admitted;
    }

    private Expression EqualKey(
        GraphKeyDescriptor original,
        Expression row,
        GraphKeyDescriptor canonical,
        Expression admitted,
        string prefix
    )
    {
        Expression equal = Expression.Constant(true);

        for (var index = 0; index < canonical.Components.Count; index++)
        {
            var component = GraphRelationalCanonicalIdentity.Component(original, canonical.Components[index].Path);
            equal = Expression.AndAlso(
                equal,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Component(component, row),
                    Field(
                        admitted,
                        prefix
                        + index
                            .ToString(CultureInfo.InvariantCulture))));
        }

        return equal;
    }

    private Expression EqualValue(
        Expression value,
        Expression admitted,
        string prefix
    )
    {
        Expression equal = Expression.Constant(true);

        for (var index = 0; index < _nodeKey.Components.Count; index++)
        {
            equal = Expression.AndAlso(
                equal,
                MySqlGraphProjection.Equal(
                    GraphKeyExpressionShape.ReadComponent(value, _nodeKey.Components[index].Path),
                    Field(admitted, prefix + index.ToString(CultureInfo.InvariantCulture))));
        }

        return equal;
    }

    private Expression Field(
        Expression row,
        string name
    ) => MySqlGraphProjection.Property(row, _tables.Metadata.FindProperty(name)!);

    private static string[] Columns(
        GraphKeyDescriptor key,
        string prefix
    ) => key
        .Components
        .Select((_, index) =>
            prefix + index.ToString(CultureInfo.InvariantCulture))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private string[] EdgeColumns() => _edgeKey is { } key
        ? Columns(key, "E")
        : Columns(_nodeKey, "S")
            .Concat(Columns(_nodeKey, "T"))
            .Append("Kind")

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
}
