namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
{
    internal IReadOnlyList<IEntityType> ConsumedEntities()
    {
        var visitor = new MySqlGraphSourceDependencies(_context.Model);

        // WHY: ConsumedEntities appends _request.Binding.Descriptor.Sources entries directly in their existing
        // traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.Binding.Descriptor.Sources.Count; index++)
        {
            var source = _request.Binding.Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            visitor.Add(source.Metadata);

            // WHY: Visit source.Roles in captured order while collecting the actual query dependencies.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (role.Kind is GraphRoleKind.SourceFilter
                    && role.Expression is { } filter)
                {
                    visitor.Visit(filter);
                }
            }
        }

        foreach (var predicate in _request.NodeDataPredicates.Concat(_request.EdgeDataPredicates))
        {
            visitor.AddType(predicate.EntityType);
            visitor.Visit(predicate.Predicate);
        }

        return visitor.Entities;
    }

    private Expression DataAdmission(
        GraphSourceDescriptor source,
        Expression row,
        IReadOnlyList<GraphTraversalDataPredicate> predicates
    )
    {
        Expression result = Expression.Constant(true);

        // WHY: DataAdmission folds predicates operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var predicateIndex = 0; predicateIndex < predicates.Count; predicateIndex++)
        {
            var predicate = predicates[predicateIndex];

            if (predicate.EntityType == source.Metadata.ClrType)
            {
                result = Expression.AndAlso(result, MySqlGraphProjection.Apply(predicate.Predicate, row));

                continue;
            }

            var projections = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.ValueType == predicate.EntityType
                    && role.Expression is not null)
                .ToArray();

            foreach (var projection in projections)
            {
                var navigation = projection.NavigationName is { } name
                    ? source.Metadata.FindNavigation(name)
                    : null;

                Expression condition;

                if (navigation is not null)
                {
                    var target = Expression.Parameter(navigation.TargetEntityType.ClrType, "data");
                    Expression related = Expression.Constant(true);

                    for (var component = 0; component < navigation.ForeignKey.Properties.Count; component++)
                    {
                        var dependent = navigation.IsOnDependent
                            ? row
                            : target;

                        var principal = navigation.IsOnDependent
                            ? target
                            : row;

                        related = Expression.AndAlso(
                            related,
                            MySqlGraphProjection.Equal(
                                MySqlGraphProjection.Property(dependent, navigation.ForeignKey.Properties[component]),
                                MySqlGraphProjection.Property(
                                    principal,
                                    navigation.ForeignKey.PrincipalKey.Properties[component])));
                    }

                    related = Expression.AndAlso(related, MySqlGraphProjection.Apply(predicate.Predicate, target));
                    condition = MySqlGraphSourceQuery.Any(
                        MySqlGraphSourceQuery.Root(
                            _context,
                            navigation.TargetEntityType),
                        Expression.Lambda(related, target));
                }
                else
                {
                    condition = MySqlGraphProjection.Apply(
                        predicate.Predicate,
                        MySqlGraphProjection.Apply(projection.Expression!, row));
                }

                var applicability = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.Name == projection.Name
                    && role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection));

                if (applicability?.Expression is { } appliesTo)
                {
                    condition = Expression.OrElse(
                        Expression.Not(MySqlGraphProjection.Apply(appliesTo, row)),
                        condition);
                }

                result = Expression.AndAlso(result, condition);
            }
        }

        return result;
    }

    private static Dictionary<string, Expression> Members(
        GraphKeyDescriptor key,
        Expression row,
        string prefix
    )
    {
        var result = new Dictionary<string, Expression>(StringComparer.Ordinal)
        {
            [prefix] = MySqlGraphProjection.ReadKey(key, row),
        };

        for (var index = 0; index < key.CanonicalPaths.Count; index++)
        {
            var path = key.CanonicalPaths[index];

            if (path.Count > 0)
            {
                result[prefix + "." + string.Join(".", path)] =
                    MySqlGraphProjection.Component(key, index, row);
            }
        }

        return result;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async ValueTask<bool> SameOriginalAsync(
        GraphSourceDescriptor first,
        IReadOnlyList<object?> firstKey,
        GraphSourceDescriptor second,
        IReadOnlyList<object?> secondKey,
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        if (MySqlGraphPhysicalIdentity.Correspondence(first, second) is null)
        {
            return false;
        }

        var firstRoot = MySqlGraphSourceQuery.Addresses(
            Root(first),
            MySqlGraphSourceQuery.Locator(first),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(firstKey.ToArray())]);

        var secondRoot = MySqlGraphSourceQuery.Addresses(
            Root(second),
            MySqlGraphSourceQuery.Locator(second),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(secondKey.ToArray())]);

        var left = Expression.Parameter(firstRoot.ElementType, "firstPrincipal");
        var right = Expression.Parameter(secondRoot.ElementType, "secondPrincipal");
        var same = MySqlGraphPhysicalIdentity.Same(first, left, second, right);
        var present = MySqlGraphSourceQuery.Any(secondRoot, Expression.Lambda(same, right));
        var query = MySqlGraphSourceQuery.Select<bool>(firstRoot, Expression.Lambda(present, left));
        var result = await query
            .AnyAsync(value => value, cancellationToken)
            .ConfigureAwait(false);

        session.Validate(cancellationToken);

        return result;
    }

    private sealed class NativeComponents : ExpressionVisitor
    {
        private readonly Expression _row;
        private readonly IReadOnlyDictionary<string, Expression> _values;

        public NativeComponents(
            Expression row,
            IReadOnlyDictionary<string, Expression> values
        )
        {
            _row = row;
            _values = values;
        }

        protected override Expression VisitMember(
            MemberExpression node
        ) => ReferenceEquals(node.Expression, _row) && _values.TryGetValue(node.Member.Name, out var value)
            ? value
            : base.VisitMember(node);

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        ) => node.Method.DeclaringType == typeof(EF)
            && node.Method.Name == nameof(EF.Property)
            && ReferenceEquals(node.Arguments[0], _row)
            && node.Arguments[1] is ConstantExpression { Value: string name }
            && _values.TryGetValue(name, out var value)
                ? value
                : base.VisitMethodCall(node);
    }
}
