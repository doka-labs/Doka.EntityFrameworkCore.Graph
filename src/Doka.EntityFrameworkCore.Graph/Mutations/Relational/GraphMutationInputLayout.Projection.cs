namespace Doka.EntityFrameworkCore.Graph;

internal partial class GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
{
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
    }

    private static Expression Typed(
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

    private static NewExpression Tuple(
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
}
