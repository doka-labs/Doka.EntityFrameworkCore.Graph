namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Evaluates declared edge-data inputs once and compares supplied values through native mapped equality.
/// </summary>
internal static class GraphMutationValues
{
    private static readonly ConditionalWeakTable<Type, ChangeReader> s_changeReaders = new();

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>
    /// Completes one native creation without evaluating Host initializers or guessing omitted values.
    /// </summary>
    internal static IReadOnlyDictionary<IProperty, object?> CreationValues(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> structure,
        IReadOnlyDictionary<IProperty, object?>? supplied
    )
    {
        // WHY: The held structural address remains immutable. Payload claims must not become
        // additional lookup predicates when the inserted original is resolved through that address.
        var values = new Dictionary<IProperty, object?>(structure.Count + (supplied?.Count ?? 0));

        foreach (var pair in structure)
        {
            values.Add(pair.Key, pair.Value);
        }

        if (supplied is not null)
        {
            // WHY: Insert claims one at a time so a duplicate cannot replace a protected structural value.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var pair in supplied)
            {
                if (!values.TryAdd(pair.Key, pair.Value))
                {
                    throw Invalid("Mapped input data cannot replace a protected original structure value.");
                }
            }
        }

        var assigned = 0;

        // WHY: Keep ordered index access to fill selected creation properties in their declared coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.CreationProperties.Count; index++)
        {
            var creation = source.CreationProperties[index];
            var property = creation.Property.Metadata;

            if (values.TryGetValue(property, out var value))
            {
                if (!creation.CanAssignForNativeInsert)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "A supplied original destination does not admit native insertion assignments.");
                }

                if (value is null
                    && !property.IsNullable)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A required original destination cannot receive an explicit null.");
                }

                assigned++;
            }
            else if (!creation.CanOmitForNativeInsert)
            {
                // WHY: A data role and a server producer are independent facts. Omission may
                // consume a qualified native producer, but cannot invent a CLR replacement value.
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The original requires an explicitly mapped creation value for this destination.");
            }
        }

        return assigned != values.Count
            ? throw Invalid("An original creation contains a destination outside its actual mapped source.")
            : values;
    }

    /// <summary>Resolves selected fields against the existing typed assignment authority.</summary>
    internal static Claims ReadChanges<TData>(
        GraphSourceDescriptor source,
        GraphData<TData> mapping,
        GraphDataChanges<TData> changes,
        GraphExecutionScope execution
    )
    {
        var claims = new Claims(execution);

        try
        {
            // WHY: Keep ordered index access to snapshot mapped changes in their supplied assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < changes.Assignments.Count; index++)
            {
                var assignment = changes.Assignments[index];
                var roles = source
                    .Roles
                    .Where(role => role.Kind is GraphRoleKind.DataAssignment
                        && role.Name == mapping.Name
                        && role.ValueType == typeof(TData)
                        && role.Expression is { } expression
                        && SameField(expression, assignment.Property))
                    .ToArray();

                if (roles.Length != 1
                    || roles[0].Properties.Count != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A selected update field must identify exactly one mapped data assignment.");
                }

                var role = roles[0];
                var value = assignment.Value;

                if ((role.Flags & GraphRoleFlags.Optional) != 0)
                {
                    var optional = s_changeReaders
                        .GetValue(
                            assignment.Property.ReturnType,
                            static type => new ChangeReader(type))
                        .Read(value);

                    if (!optional.IsSpecified)
                    {
                        continue;
                    }

                    value = optional.Value;
                }

                if (claims.Values.ContainsKey(role.Properties[0].Metadata))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "An update cannot assign the same mapped destination more than once.");
                }

                claims.Add(role.Properties[0].Metadata, value);
            }

            return claims;
        }
        catch
        {
            claims.Dispose();

            throw;
        }
    }

    internal static bool SameField(
        LambdaExpression left,
        LambdaExpression right
    )
    {
        var first = left.Body;
        var second = right.Body;

        while (first is UnaryExpression { NodeType: ExpressionType.Convert } conversion)
        {
            first = conversion.Operand;
        }

        while (second is UnaryExpression { NodeType: ExpressionType.Convert } conversion)
        {
            second = conversion.Operand;
        }

        while (first is MemberExpression a
            && second is MemberExpression b)
        {
            if (a.Member != b.Member
                || a.Expression is null
                || b.Expression is null)
            {
                return false;
            }

            first = a.Expression;
            second = b.Expression;
        }

        return first == left.Parameters[0] && second == right.Parameters[0];
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains the typed request without boxing its data or evaluating getters during inquiry.</summary>
    internal interface IInput
    {
        /// <summary>Gets the exact declared typed-role name.</summary>
        string Name { get; }

        /// <summary>Gets the actual mapped input type, preserving declared nullable forms.</summary>
        Type DataType { get; }

        /// <summary>Inspects role metadata without evaluating input getters.</summary>
        bool IsMapped(
            GraphSourceDescriptor source
        );

        /// <summary>Evaluates one source's actual assignments into owned scalar claims.</summary>
        Claims Read(
            GraphSourceDescriptor source,
            GraphExecutionScope execution
        );
    }

    /// <summary>Owns typed input; compiled accessors remain weakly associated with immutable role metadata.</summary>
    internal sealed class Input<TData> : IInput
    {
        private static readonly ConditionalWeakTable<GraphRoleDescriptor, Accessor> s_accessors = new();
        private readonly GraphData<TData> _mapping;
        private readonly bool _snapshotAssignments;
        private readonly TData _values;
        private List<(GraphRoleDescriptor Role, Supplied Value)>? _snapshots;

        public Input(
            GraphData<TData> mapping,
            TData values,
            bool snapshotAssignments = false
        )
        {
            _mapping = mapping;
            _values = values;
            _snapshotAssignments = snapshotAssignments;
        }

        /// <inheritdoc />
        public string Name => _mapping.Name;

        /// <inheritdoc />
        public Type DataType => typeof(TData);

        /// <inheritdoc />
        public bool IsMapped(
            GraphSourceDescriptor source
        )
        {
            // WHY: Keep ordered index access to stop at the first role matching the mapped input.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < source.Roles.Count; index++)
            {
                if (Matches(source.Roles[index]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc />
        public Claims Read(
            GraphSourceDescriptor source,
            GraphExecutionScope execution
        )
        {
            var claims = new Claims(execution);

            try
            {
                var mapped = false;

                // WHY: Keep ordered index access to read mapped claims in their existing assignment order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < source.Roles.Count; index++)
                {
                    var role = source.Roles[index];

                    if (!Matches(role))
                    {
                        continue;
                    }

                    mapped = true;
                    var supplied = role.Constant is { } constant
                        ? Supplied.Present(constant.Value)
                        : ReadAssignment(role);

                    if (supplied.IsSpecified)
                    {
                        claims.Add(role.Properties[0].Metadata, supplied.Value);
                    }
                }

                if (!mapped)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "The actual original source does not declare this typed edge-data role.");
                }

                return claims;
            }
            catch
            {
                claims.Dispose();

                throw;
            }
        }

        private Supplied ReadAssignment(
            GraphRoleDescriptor role
        )
        {
            if (!_snapshotAssignments)
            {
                return s_accessors
                    .GetValue(role, static selected => new Accessor(selected))
                    .Read(_values);
            }

            _snapshots ??= [];

            // WHY: Keep ordered index access to resolve prior snapshots in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _snapshots.Count; index++)
            {
                var prior = _snapshots[index];

                if (role.Flags == prior.Role.Flags
                    && GraphDeclarationMerge.Equivalent(role.Expression, prior.Role.Expression))
                {
                    return prior.Value;
                }
            }

            var supplied = s_accessors
                .GetValue(role, static selected => new Accessor(selected))
                .Read(_values);

            _snapshots.Add((role, supplied));

            return supplied;
        }

        private bool Matches(
            GraphRoleDescriptor role
        ) => role.Kind is GraphRoleKind.DataAssignment
            && StringComparer.Ordinal.Equals(role.Name, Name)
            && role.ValueType == DataType;

        private sealed class Accessor
        {
            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal Accessor(
                GraphRoleDescriptor role
            )
            {
                var expression = role.Expression
                    ?? throw Invalid("A nonconstant data assignment has no declared typed input.");

                if (expression.Parameters.Count != 1
                    || expression.Parameters[0].Type != typeof(TData)
                    || role.Properties.Count != 1)
                {
                    throw Invalid("The declared data assignment lost its actual input or destination type.");
                }

                var present = typeof(Supplied).GetMethod(
                        nameof(Supplied.Present),
                        BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw Invalid("The supplied-value constructor is unavailable.");

                Expression body;

                if ((role.Flags & GraphRoleFlags.Optional) != 0)
                {
                    var input = Expression.Variable(expression.ReturnType, "input");
                    var hasValue = Expression.Property(input, nameof(GraphValue<>.IsSpecified));
                    var value = Expression.Property(input, nameof(GraphValue<>.Value));
                    body = Expression.Block(
                        [input],
                        Expression.Assign(input, expression.Body),
                        Expression.Condition(
                            hasValue,
                            Expression.Call(
                                present,
                                Expression.Convert(
                                    value,
                                    typeof(object))),
                            Expression.Default(typeof(Supplied))));
                }
                else
                {
                    body = Expression.Call(present, Expression.Convert(expression.Body, typeof(object)));
                }

                // WHY: Keep one closed typed delegate per actual role. DynamicInvoke would box the
                // data struct, wrap getter failures, and reflect for every input assignment.
                Read = Expression
                    .Lambda<Func<TData, Supplied>>(body, expression.Parameters[0])
                    .Compile();
            }

            internal Func<TData, Supplied> Read { get; }
        }
    }

    private sealed class ChangeReader
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal ChangeReader(
            Type type
        )
        {
            var input = Expression.Parameter(typeof(object), "input");
            var optional = Expression.Convert(input, type);
            var present = typeof(Supplied).GetMethod(
                nameof(Supplied.Present),
                BindingFlags.Static | BindingFlags.NonPublic)!;

            var body = Expression.Condition(
                Expression.Property(optional, "IsSpecified"),
                Expression.Call(present, Expression.Convert(Expression.Property(optional, "Value"), typeof(object))),
                Expression.Default(typeof(Supplied)));

            Read = Expression
                .Lambda<Func<object?, Supplied>>(body, input)
                .Compile();
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Func<object?, Supplied> Read { get; }
    }

    /// <summary>Owns detached supplied scalar values and the corresponding execution reservations.</summary>
    internal sealed class Claims : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?> _values;
        private bool _disposed;

        internal Claims(
            GraphExecutionScope execution
        )
        {
            execution.Retain(1);
            _execution = execution;
            _values = [];
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Gets explicitly supplied values; omission adds no destination or implicit default.</summary>
        internal IReadOnlyDictionary<IProperty, object?> Values => _values;

        /// <summary>Releases only client snapshots and reservations, never Host rows or native locks.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _execution.Release(_values.Count + 1L);
            _values.Clear();
        }

        /// <summary>Rejects use after its captured snapshots and reservations have been returned.</summary>
        internal void RequireCurrent() => ObjectDisposedException.ThrowIf(_disposed, this);

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        internal void Add(
            IProperty property,
            object? value
        )
        {
            if (value is null
                && !property.IsNullable)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A required mapped data destination cannot receive an explicit null.");
            }

            _execution.Retain(1);

            try
            {
                _values.Add(property, GraphRelationalProjection.Snapshot(property, value));
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly record struct Supplied(
        bool IsSpecified,
        object? Value
    )
    {
        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        [UsedImplicitly]
        internal static Supplied Present(
            object? value
        ) => new(true, value);
    }
}
