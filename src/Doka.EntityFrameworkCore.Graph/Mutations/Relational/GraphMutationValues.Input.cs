namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphMutationValues
{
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
}
