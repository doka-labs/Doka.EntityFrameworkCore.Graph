namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns the typed scalar input layout, independently of observed source provenance.</summary>
internal class GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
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
        _from = AddKey(Expression.Property(structure, nameof(EdgeInput<>.Source)), _node, nodeSource);
        _to = AddKey(Expression.Property(structure, nameof(EdgeInput<>.Target)), _node, nodeSource);
        _kind = Add(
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

            _key = AddKey(key, _edge, edgeSource);
        }

        var data = Expression.Property(row, nameof(GraphBulkInput<,,,>.Data));
        var supplied = Expression.Property(data, nameof(GraphValue<>.IsSpecified));
        var values = Expression.Property(data, nameof(GraphValue<>.Value));
        _hasData = Add(Expression.Condition(supplied, Expression.Constant(1), Expression.Constant(0)), integer);

        if (request.Mapping is { } mapping)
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
                        || role.Name != mapping.Name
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

                    Expression present = supplied;

                    if ((role.Flags & GraphRoleFlags.Optional) != 0)
                    {
                        present = Expression.AndAlso(
                            supplied,
                            Expression.Property(value, nameof(GraphValue<>.IsSpecified)));

                        value = Expression.Property(value, nameof(GraphValue<>.Value));
                    }

                    var presence = Add(
                        Expression.Condition(present, Expression.Constant(1), Expression.Constant(0)),
                        integer);

                    var destination = Add(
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

        CorrelationOrdinal = -1;

        if (captureCorrelation)
        {
            var correlationMapping = GraphMutationCorrelationMapping.Resolve(
                request.Binding.Context,
                typeof(TCorrelation));

            CorrelationOrdinal = Add(
                Expression.Property(row, nameof(GraphBulkInput<,,,>.Correlation)),
                correlationMapping);
        }

        var body = new Reduce().Visit(Expression.NewArrayInit(typeof(object), expressions));
        Projection = Expression.Lambda<Func<TInput, object?[]>>(body, input);
        _normalize = request.Normalize.Compile();
        var local = expressions.ToArray();

        foreach (var field in _data.Values)
        {
            local[field.Present] = Expression.Convert(Expression.Constant(0), typeof(object));
            local[field.Value] = Expression.Constant(null, typeof(object));
        }

        var localBody = new Reduce().Visit(Expression.NewArrayInit(typeof(object), local));
        _read = Expression
            .Lambda<Func<TInput, object?[]>>(localBody, input)
            .Compile();

        return;

        int AddKey(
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
                    GraphKeyExpressionShape.ReadComponent(value, component.Path),
                    nativeMapping,
                    component.Property is not null
                        ? source
                        : null,
                    component.Property?.Metadata);
            }

            return start;
        }

        int Add(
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
    }

    internal Expression<Func<TInput, object?[]>> Projection { get; }
    internal IReadOnlyList<GraphRelationalMutationInputColumn> Fields => _fields;
    internal int CorrelationOrdinal { get; }

    internal int Count => _fields.Count;

    internal string CorrelationColumn => CorrelationOrdinal >= 0
        ? _fields[CorrelationOrdinal].Name
        : throw Invalid("This execution did not request a native correlation column.");

    internal object?[] Read(
        TInput input,
        GraphExecutionScope execution
    )
    {
        var values = _read(input);
        var row = _normalize(input);

        if (_request.Mapping is { } mapping
            && row.Data.IsSpecified)
        {
            var supplied = new GraphMutationValues.Input<TData>(mapping, row.Data.Value, snapshotAssignments: true);

            // WHY: Use indexed traversal of the source list to read mapped claims in their existing assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < _request.Binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = _request.Binding.Descriptor.Sources[sourceIndex];

                if (source.Kind is not GraphSourceKind.Edge
                    || !supplied.IsMapped(source))
                {
                    continue;
                }

                using var claims = supplied.Read(source, execution);

                // WHY: Use indexed traversal of the role list to read mapped claims in their existing assignment order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
                {
                    var role = source.Roles[roleIndex];

                    if (_data.TryGetValue(role, out var field)
                        && claims.Values.TryGetValue(role.Properties[0].Metadata, out var value))
                    {
                        values[field.Present] = 1;
                        values[field.Value] = value;
                    }
                }
            }
        }

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = _fields[index]
                .Mapping
                .Comparer
                .Snapshot(values[index]);
        }

        return values;
    }

    /// <summary>Projects typed scalar cells for native ordinal capture or a complete SQL-only consumer.</summary>
    internal IQueryable Project(
        IQueryable<TInput> source,
        bool preserveNativeOrdinals = false
    )
    {
        var host = GraphQueryRelation.Host(source);
        var inlined = GraphQueryExpression.Replace(Projection.Body, Projection.Parameters[0], host.Selector.Body);
        var array = (NewArrayExpression)new Reduce().Visit(inlined);
        var members = new List<Expression>(array.Expressions.Count);

        for (var index = 0; index < array.Expressions.Count; index++)
        {
            var type = _fields[index].Mapping.ClrType;

            if (type.IsValueType
                && Nullable.GetUnderlyingType(type) is null)
            {
                type = typeof(Nullable<>).MakeGenericType(type);
            }

            members.Add(Typed(array.Expressions[index], type));
        }

        var carrier = Tuple(members, 0);
        var rawType = host.Raw.ElementType;
        var select = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Select),
            [rawType, carrier.Type],
            host.Raw.Expression,
            Expression.Quote(Expression.Lambda(carrier, host.Selector.Parameters)));

        var selected = host.Raw.Provider.CreateQuery(select);

        if (preserveNativeOrdinals)
        {
            // WHY: Native capture reads EF's real shaper ordinals, including client constants.
            // A set operation aligns every logical slot into SQL before that capture and can
            // split one shared volatile source value into independently evaluated expressions.
            return selected;
        }

        var none = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Take),
            [carrier.Type],
            selected.Expression,
            Expression.Constant(0));

        var combined = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Concat),
            [carrier.Type],
            selected.Expression,
            none);

        // WHY: A set-operation input is an actual SQL relation. UNION ALL with an empty
        // branch preserves duplicate source rows while preventing top-level client constants
        // for the existing MySQL SQL-only transport, which does not consume native shaper ordinals.
        return selected.Provider.CreateQuery(combined);

        static Expression Typed(
            Expression expression,
            Type type
        )
        {
            while (true)
            {
                if (expression is UnaryExpression { NodeType: ExpressionType.Convert } convert
                    && convert.Type == typeof(object))
                {
                    expression = convert.Operand;
                    continue;
                }

                return expression is ConditionalExpression condition
                    ? Expression.Condition(
                        condition.Test,
                        Typed(condition.IfTrue, type),
                        Typed(condition.IfFalse, type))
                    : expression is ConstantExpression { Value: null }
                        ? Expression.Default(type)
                        : expression.Type == type
                            ? expression
                            : Expression.Convert(expression, type);
            }
        }

        static NewExpression Tuple(
            IReadOnlyList<Expression> values,
            int start
        )
        {
            var count = Math.Min(7, values.Count - start);
            var arguments = new List<Expression>(count + 1);

            for (var index = 0; index < count; index++)
            {
                arguments.Add(values[start + index]);
            }

            if (start + count < values.Count)
            {
                arguments.Add(Tuple(values, start + count));
            }

            var definitions = new[]
            {
                typeof(ValueTuple<>),
                typeof(ValueTuple<,>),
                typeof(ValueTuple<,,>),
                typeof(ValueTuple<,,,>),
                typeof(ValueTuple<,,,,>),
                typeof(ValueTuple<,,,,,>),
                typeof(ValueTuple<,,,,,,>),
                typeof(ValueTuple<,,,,,,,>),
            };

            var type = definitions[arguments.Count - 1]
                .MakeGenericType(
                    arguments
                        .Select(value => value.Type)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());

            var constructor = type
                .GetConstructors()
                .Single();

            var fields = Enumerable
                .Range(1, count)
                .Select(index => (MemberInfo)type.GetField("Item" + index)!)
                .ToList();

            if (arguments.Count > count)
            {
                fields.Add(type.GetField("Rest")!);
            }

            return Expression.New(constructor, arguments, fields);
        }
    }

    internal GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation> Restore(
        object?[] values,
        TCorrelation correlation
    )
    {
        if (CorrelationOrdinal >= 0
            && values[CorrelationOrdinal] is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "An explicitly requested caller correlation cannot be null.");
        }

        var from = GraphRelationalProjection.Compose<TNodeKey>(
            _node,
            values
                .AsSpan(_from, _node.Components.Count)
                .ToArray());

        var to = GraphRelationalProjection.Compose<TNodeKey>(
            _node,
            values
                .AsSpan(_to, _node.Components.Count)
                .ToArray());

        var structure = new EdgeInput<TNodeKey>(
            from,
            to,
            values[_kind] is { } kind
                ? (EdgeKind)Convert.ToInt32(kind, CultureInfo.InvariantCulture)
                : null);

        var key = default(GraphValue<TEdgeKey>);

        if (_request.Named)
        {
            var actual = _edge is not null
                ? GraphRelationalProjection.Compose<TEdgeKey>(
                    _edge,
                    values
                        .AsSpan(_key, _edge.Components.Count)
                        .ToArray())
                : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(
                    from,
                    to,
                    _request.Binding.ResolveKind(structure));

            key = GraphValue.Specified(actual);
        }

        return new GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>(
            key,
            structure,
            default,
            CorrelationOrdinal >= 0
                ? (TCorrelation)values[CorrelationOrdinal]!
                : correlation);
    }

    internal GraphMutationValues.IInput? Input(
        object?[] values
    ) => _request.Mapping is { } mapping
        ? new FrozenInput(
            mapping.Name,
            _data,
            values,
            Convert.ToInt32(values[_hasData], CultureInfo.InvariantCulture) != 0)
        : null;

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed class FrozenInput : GraphMutationValues.IInput
    {
        private readonly Dictionary<GraphRoleDescriptor, (int Present, int Value)> _fields;
        private readonly bool _supplied;
        private readonly object?[] _values;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public FrozenInput(
            string name,
            Dictionary<GraphRoleDescriptor, (int Present, int Value)> fields,
            object?[] values,
            bool supplied
        )
        {
            Name = name;
            _fields = fields;
            _values = values;
            _supplied = supplied;
        }

        public string Name { get; }

        public Type DataType => typeof(TData);

        public bool IsMapped(
            GraphSourceDescriptor source
        ) => source.Roles.Any(_fields.ContainsKey);

        public GraphMutationValues.Claims Read(
            GraphSourceDescriptor source,
            GraphExecutionScope execution
        )
        {
            var claims = new GraphMutationValues.Claims(execution);

            try
            {
                for (var index = 0; _supplied && index < source.Roles.Count; index++)
                {
                    var role = source.Roles[index];

                    if (_fields.TryGetValue(role, out var field)
                        && Convert.ToInt32(_values[field.Present], CultureInfo.InvariantCulture) != 0)
                    {
                        claims.Add(role.Properties[0].Metadata, _values[field.Value]);
                    }
                }

                return claims;
            }
            catch
            {
                claims.Dispose();

                throw;
            }
        }
    }

    /// <summary>Reduces only the declared input/value constructors before ordinary SQL translation.</summary>
    private sealed class Reduce : ExpressionVisitor
    {
        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            var owner = Visit(node.Expression);

            if (owner is NewExpression { Constructor: { } constructor } created)
            {
                var parameters = constructor.GetParameters();

                for (var index = 0; index < parameters.Length; index++)
                {
                    if (string.Equals(parameters[index].Name, node.Member.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Visit(created.Arguments[index]);
                    }
                }
            }

            if (owner is MemberInitExpression initialized)
            {
                // WHY: Use indexed traversal of the binding list to resolve the first exact assignment in the existing
                // expression-binding order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var bindingIndex = 0; bindingIndex < initialized.Bindings.Count; bindingIndex++)
                {
                    var binding = initialized.Bindings[bindingIndex];

                    if (binding is MemberAssignment assignment
                        && assignment.Member == node.Member)
                    {
                        return Visit(assignment.Expression);
                    }
                }
            }

            if (owner is MethodCallExpression call
                && call.Method.DeclaringType == typeof(GraphValue)
                && call.Method.IsGenericMethod
                && call.Method.GetGenericArguments()
                    .Length
                == 1
                && node.Member.DeclaringType == call.Method.ReturnType)
            {
                // WHY: Only the declared typed factories have presence semantics that SQL can inline;
                // an unrelated same-name method must retain its ordinary evaluation behavior.
                return (call.Method.Name, node.Member.Name) switch
                {
                    (nameof(GraphValue.Specified), nameof(GraphValue<>.IsSpecified)) => Expression.Constant(true),
                    (nameof(GraphValue.Specified), nameof(GraphValue<>.Value)) => Visit(call.Arguments[0]),
                    (nameof(GraphValue.Omitted), nameof(GraphValue<>.IsSpecified)) => Expression.Constant(false),
                    (nameof(GraphValue.Omitted), nameof(GraphValue<>.Value)) => Expression.Default(node.Type),
                    _ => node.Update(owner),
                };
            }

            return owner is DefaultExpression
                ? Expression.Default(node.Type)
                : node.Update(owner);
        }
    }
}
