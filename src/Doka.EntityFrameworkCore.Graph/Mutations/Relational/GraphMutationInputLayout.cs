namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns the typed scalar input layout, independently of observed source provenance.</summary>
internal partial class GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private readonly Dictionary<GraphRoleDescriptor, (int Present, int Value)> _data = [];
    private readonly GraphKeyDescriptor? _edge;
    private readonly List<GraphRelationalMutationInputColumn> _fields = [];
    private readonly int _from;
    private readonly int _hasData;
    private readonly int _key;
    private readonly int _kind;
    private readonly GraphKeyDescriptor _node;
    private readonly Func<TInput, GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>> _normalize;
    private readonly Func<TInput, object?[]> _read;
    private readonly GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _request;
    private readonly int _to;

    internal GraphMutationInputLayout(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool captureCorrelation
    )
    {
        _request = request;
        var descriptor = request.Binding.Descriptor;
        var nodeSource = descriptor.Sources.First(source =>
            source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        _node = nodeSource.Key ?? throw Invalid("Bulk input requires its actual canonical node layout.");
        var edgeSource = descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge);
        _edge = descriptor.IsMultigraph
            ? edgeSource.Key
            : null;

        var input = request.Normalize.Parameters[0];
        var row = request.Normalize.Body;
        var structure = Expression.Property(
            row,
            nameof(GraphBulkInput<,,,>.Structure));

        var mappings = request.Binding.Context.GetService<IRelationalTypeMappingSource>();
        var integer = mappings.FindMapping(typeof(int))
            ?? throw Invalid("The provider has no actual scalar state mapping.");

        List<Expression> expressions = [];
        _from = AddKey(
            expressions,
            mappings,
            Expression.Property(structure, nameof(EdgeInput<>.Source)),
            _node,
            nodeSource);

        _to = AddKey(
            expressions,
            mappings,
            Expression.Property(structure, nameof(EdgeInput<>.Target)),
            _node,
            nodeSource);

        _kind = Add(
            expressions,
            Expression.Convert(
                Expression.Property(structure, nameof(EdgeInput<>.Kind)),
                typeof(int?)),
            integer);

        _key = -1;

        if (request.Named
            && _edge is not null)
        {
            var key = Expression.Property(
                Expression.Property(row, nameof(GraphBulkInput<,,,>.Key)),
                nameof(GraphValue<>.Value));

            _key = AddKey(expressions, mappings, key, _edge, edgeSource);
        }

        var data = Expression.Property(row, nameof(GraphBulkInput<,,,>.Data));
        var supplied = Expression.Property(data, nameof(GraphValue<>.IsSpecified));
        var values = Expression.Property(data, nameof(GraphValue<>.Value));
        _hasData = Add(
            expressions,
            Expression.Condition(supplied, Expression.Constant(1), Expression.Constant(0)),
            integer);

        if (request.Mapping is { } mapping)
        {
            AddDataRoles(expressions, descriptor, mapping.Name, supplied, values, integer);
        }

        CorrelationOrdinal = -1;

        if (captureCorrelation)
        {
            var correlationMapping = GraphMutationCorrelationMapping.Resolve(
                request.Binding.Context,
                typeof(TCorrelation));

            CorrelationOrdinal = Add(
                expressions,
                Expression.Property(row, nameof(GraphBulkInput<,,,>.Correlation)),
                correlationMapping);
        }

        var body = new Reduce().Visit(Expression.NewArrayInit(typeof(object), expressions));
        Projection = Expression.Lambda<Func<TInput, object?[]>>(body, input);
        _normalize = request.Normalize.Compile();
        _read = Expression
            .Lambda<Func<TInput, object?[]>>(LocalReadBody(expressions), input)
            .Compile();
    }

    internal Expression<Func<TInput, object?[]>> Projection { get; }
    internal IReadOnlyList<GraphRelationalMutationInputColumn> Fields => _fields;
    internal int CorrelationOrdinal { get; }

    internal int Count => _fields.Count;

    internal string CorrelationColumn => CorrelationOrdinal >= 0
        ? _fields[CorrelationOrdinal].Name
        : throw Invalid("This execution did not request a native correlation column.");

    private void AddDataRoles(
        List<Expression> expressions,
        GraphModelDescriptor descriptor,
        string mappingName,
        Expression supplied,
        Expression values,
        RelationalTypeMapping integer
    )
    {
        List<(GraphRoleDescriptor Role, int Present, int Value)> shared = [];

        // WHY: Use indexed traversal of the source list to validate and capture the supplied coordinate lists in
        // their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
        {
            var source = descriptor.Sources[sourceIndex];

            // WHY: Use indexed traversal of the role list to validate and capture the supplied coordinate lists in
            // their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (source.Kind is not GraphSourceKind.Edge
                    || role.Kind is not GraphRoleKind.DataAssignment
                    || role.Name != mappingName
                    || role.ValueType != typeof(TData))
                {
                    continue;
                }

                var prior = shared.FindIndex(item => role.Expression is { } expression
                    && item.Role.Expression is { } other
                    && GraphMutationValues.SameField(expression, other)
                    && ReferenceEquals(role.Properties[0].Metadata, item.Role.Properties[0].Metadata));

                if (prior >= 0)
                {
                    _data.Add(role, (shared[prior].Present, shared[prior].Value));

                    continue;
                }

                var property = role.Properties[0].Metadata;
                var value = role.Constant is { } constant
                    ? Expression.Constant(constant.Value, property.ClrType)
                    : GraphRelationalProjection.Apply(role.Expression!, values);

                var present = supplied;

                if ((role.Flags & GraphRoleFlags.Optional) != 0)
                {
                    present = Expression.AndAlso(
                        supplied,
                        Expression.Property(value, nameof(GraphValue<>.IsSpecified)));

                    value = Expression.Property(value, nameof(GraphValue<>.Value));
                }

                var presence = Add(
                    expressions,
                    Expression.Condition(present, Expression.Constant(1), Expression.Constant(0)),
                    integer);

                var destination = Add(
                    expressions,
                    Expression.Condition(
                        present,
                        Expression.Convert(value, typeof(object)),
                        Expression.Constant(null, typeof(object))),
                    property.GetRelationalTypeMapping(),
                    source,
                    property);

                _data.Add(role, (presence, destination));
                shared.Add((role, presence, destination));
            }
        }
    }

    private Expression LocalReadBody(
        List<Expression> expressions
    )
    {
        var local = expressions.ToArray();

        foreach (var field in _data.Values)
        {
            local[field.Present] = Expression.Convert(Expression.Constant(0), typeof(object));
            local[field.Value] = Expression.Constant(null, typeof(object));
        }

        return new Reduce().Visit(Expression.NewArrayInit(typeof(object), local));
    }

    private int AddKey(
        List<Expression> expressions,
        IRelationalTypeMappingSource mappings,
        Expression value,
        GraphKeyDescriptor key,
        GraphSourceDescriptor source
    )
    {
        var start = _fields.Count;

        // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var nativeMapping = component.NativeMapping
                ?? mappings.FindMapping(component.ClrType)
                ?? throw Invalid("A canonical bulk component has no qualified native mapping.");

            Add(
                expressions,
                GraphKeyExpressionShape.ReadComponent(value, component.Path),
                nativeMapping,
                component.Property is not null
                    ? source
                    : null,
                component.Property?.Metadata);
        }

        return start;
    }

    private int Add(
        List<Expression> expressions,
        Expression value,
        RelationalTypeMapping innerMapping,
        GraphSourceDescriptor? source = null,
        IProperty? property = null
    )
    {
        var index = _fields.Count;
        _fields.Add(
            new GraphRelationalMutationInputColumn(
                "c" + index.ToString(CultureInfo.InvariantCulture),
                innerMapping,
                source,
                property));

        expressions.Add(Expression.Convert(value, typeof(object)));

        return index;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
