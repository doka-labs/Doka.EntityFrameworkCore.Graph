namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Shares one native occurrence per observed population across a closed scalar or filter plan.</summary>
internal static class MySqlGraphObservedQueryPlan
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Composes native scalar reads over one grouped owner row without reopening copied populations.</summary>
    internal static IQueryable<object?[]> Project(
        IQueryable root,
        ParameterExpression row,
        IReadOnlyList<Expression> values,
        Expression ordinal,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    ) => Select<object?[]>(root, row, Expression.NewArrayInit(typeof(object), values), ordinal, inputs);

    /// <summary>Projects one native result without repeating any of its borrowed observed roots.</summary>
    internal static IQueryable<T> Select<T>(
        IQueryable root,
        ParameterExpression row,
        Expression value,
        Expression ordinal,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    )
    {
        inputs.RequireCurrent();

        if (inputs.Frame.Lease.Context.Database.IsMariaDb())
        {
            return MySqlGraphSourceQuery.Select<T>(root, Expression.Lambda(value, row));
        }

        var plan = new Plan(root, row, [value], [], inputs, ordinal);

        if (!plan.HasObserved)
        {
            return MySqlGraphSourceQuery.Select<T>(root, Expression.Lambda(value, row));
        }

        return MySqlGraphSourceQuery.Select<T>(
            plan.Grouped,
            Expression.Lambda(plan.Lower(value), plan.Group));
    }

    /// <summary>Preserves the actual base row while resolving observed predicates through native aggregates.</summary>
    internal static IQueryable Filter(
        IQueryable root,
        LambdaExpression predicate,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        IReadOnlyList<IQueryable>? externalRoots = null,
        GraphSourceDescriptor? source = null
    )
    {
        inputs.RequireCurrent();

        if (inputs.Frame.Lease.Context.Database.IsMariaDb())
        {
            return MySqlGraphSourceQuery.Where(root, predicate);
        }

        var row = predicate.Parameters[0];
        var locator = source is null
            ? []
            : MySqlGraphSourceQuery
                .Locator(source)
                .ToArray();

        var parts = locator
            .Select(property => MySqlGraphProjection.Property(row, property))
            .ToArray();

        var identity = parts.Length == 0
            ? row
            : Pack(parts);

        var plan = new Plan(root, row, [predicate.Body], externalRoots ?? [], inputs, identity);

        if (!plan.HasObserved)
        {
            return MySqlGraphSourceQuery.Where(root, predicate);
        }

        var filtered = MySqlGraphSourceQuery.Where(
            plan.Grouped,
            Expression.Lambda(plan.Lower(predicate.Body), plan.Group));

        if (source is not null)
        {
            var outer = Expression.Parameter(root.ElementType, "observedPhysicalOwner");
            var keys = Unpack(plan.Key, parts.Length);
            Expression equal = Expression.Constant(true);

            for (var index = 0; index < locator.Length; index++)
            {
                equal = Expression.AndAlso(
                    equal,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(outer, locator[index]),
                        keys[index]));
            }

            return MySqlGraphSourceQuery.Where(
                root,
                Expression.Lambda(
                    MySqlGraphSourceQuery.Any(
                        filtered,
                        Expression.Lambda(equal, plan.Group)),
                    outer));
        }

        var selected = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Select),
            [filtered.ElementType, root.ElementType],
            filtered.Expression,
            Expression.Quote(Expression.Lambda(plan.Key, plan.Group)));

        return root.Provider.CreateQuery(selected);
    }

    private static LambdaExpression Lambda(
        Expression expression
    ) => (LambdaExpression)(
        expression is UnaryExpression { NodeType: ExpressionType.Quote } quote
            ? quote.Operand
            : expression);

    private static Expression Apply(
        LambdaExpression lambda,
        Expression row
    ) => Replace(lambda.Body, lambda.Parameters[0], row);

    private static Expression Replace(
        Expression body,
        Expression original,
        Expression replacement
    ) => new Substitution(original, replacement).Visit(body)!;

    private static Expression Pack(
        Expression[] parts
    )
    {
        var result = parts[^1];

        for (var index = parts.Length - 2; index >= 0; index--)
        {
            var left = parts[index];
            var type = typeof(Pair<,>).MakeGenericType(left.Type, result.Type);
            result = Expression.New(
                type.GetConstructor([left.Type, result.Type])!,
                [left, result],
                type.GetProperty(nameof(Pair<,>.Left))!,
                type.GetProperty(nameof(Pair<,>.Right))!);
        }

        return result;
    }

    private static Expression[] Unpack(
        Expression key,
        int count
    )
    {
        var parts = new Expression[count];

        for (var index = 0; index < count - 1; index++)
        {
            parts[index] = Expression.Property(key, nameof(Pair<,>.Left));
            key = Expression.Property(key, nameof(Pair<,>.Right));
        }

        parts[^1] = key;

        return parts;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private sealed class Plan
    {
        private readonly ParameterExpression _base;
        private readonly Root _basis;
        private readonly IReadOnlyList<IQueryable> _external;
        private readonly ParameterExpression _flat;
        private readonly Expression _identity;
        private readonly List<Root> _ordered = [];

        private readonly Dictionary<MySqlGraphObservedRelation, Root> _relations =
            new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<Expression, Root> _roots = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Root, Expression> _rows = [];

        internal Plan(
            IQueryable root,
            ParameterExpression row,
            IReadOnlyList<Expression> values,
            IReadOnlyList<IQueryable> external,
            MySqlGraphObservedRelation.ObservedQueryInputs inputs,
            Expression identity
        )
        {
            inputs.RequireCurrent();
            inputs.RequireQueryProvider(root.Provider);
            _base = row;
            _identity = identity;
            _external = external;
            var basis = new Root(root.Expression, null);
            _basis = basis;
            _roots.Add(root.Expression, basis);
            _ordered.Add(basis);

            if (MySqlGraphObservedRelation.TryQueryRoot(root.Expression, out var actual))
            {
                basis.Relation = actual.Relation;
                _relations.Add(actual.Relation, basis);
            }

            var discover = new Discovery(this);

            // WHY: Discover observed roots by visiting the captured input expressions in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var valueIndex = 0; valueIndex < values.Count; valueIndex++)
            {
                var value = values[valueIndex];

                discover.Visit(value);
            }

            foreach (var relation in _relations.Keys)
            {
                inputs.RequireRelation(relation);

                var flags = _relations[relation].Flags;

                // WHY: Require every comparison flag to borrow the exact private-row inputs before composing observed
                // joins.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var flagIndex = 0; flagIndex < flags.Count; flagIndex++)
                {
                    var flag = flags[flagIndex];

                    if (!ReferenceEquals(flag.Inputs, inputs.RequirePrivateInputs()))
                    {
                        throw Invalid("An observed comparison must borrow its exact original private-row inputs.");
                    }
                }
            }

            // WHY: Validate each external root's provider against the same input envelope before composing joined
            // roots.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var externalIndex = 0; externalIndex < external.Count; externalIndex++)
            {
                var externalRoot = external[externalIndex];

                inputs.RequireQueryProvider(externalRoot.Provider);
            }

            HasObserved = _relations.Count != 0;
            var flat = root;
            var current = Expression.Parameter(flat.ElementType, "observedPlanBase");
            _rows.Add(basis, current);

            foreach (var item in _ordered.Skip(1))
            {
                var type = item.Relation?.Query.ElementType
                    ?? root.Provider.CreateQuery(item.Expression)
                        .ElementType;

                _rows.Add(item, Expression.Parameter(type, "observedFutureRoot"));
            }

            var tokens = _rows.ToDictionary(pair => pair.Key, pair => pair.Value);
            var candidates = new CandidateCollector(this);

            // WHY: Visit the captured input expressions to collect candidate predicates before adding observed joins.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var valueIndex = 0; valueIndex < values.Count; valueIndex++)
            {
                var value = values[valueIndex];

                candidates.Visit(value);
            }

            foreach (var item in _ordered.Skip(1))
            {
                var right = item.Relation is { } relation
                    ? relation.QueryPlan(item.Flags)
                    : root.Provider.CreateQuery(item.Expression);

                var left = Expression.Parameter(flat.ElementType, "observedPlanLeft");
                var rightRow = Expression.Parameter(right.ElementType, "observedPlanRight");
                var known = _rows[item];
                var envelope = item.Candidates.Count == 0
                    ? Expression.Constant(true)
                    : item.Candidates.Aggregate((Expression)Expression.Constant(false), Expression.OrElse);

                // WHY: Substitute each known row token into the current envelope before introducing the next joined
                // root.
                // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
                foreach (var token in tokens)
                {
                    envelope = Replace(envelope, token.Value, _rows[token.Key]);
                }

                envelope = Replace(envelope, known, rightRow);
                envelope = Replace(envelope, current, left);
                envelope = new AvailableRows(
                    _rows
                        .Where(pair => pair.Value is ParameterExpression future
                            && !ReferenceEquals(pair.Key, item)
                            && !ReferenceEquals(future, current))
                        .Select(pair => pair.Value)
                        .ToArray()).Visit(envelope);

                right = MySqlGraphSourceQuery.Where(right, Expression.Lambda(envelope, rightRow));
                var pairType = typeof(Pair<,>).MakeGenericType(flat.ElementType, right.ElementType);
                var constructor = pairType.GetConstructor([flat.ElementType, right.ElementType])!;
                var leftProperty = pairType.GetProperty(nameof(Pair<,>.Left))!;
                var rightProperty = pairType.GetProperty(nameof(Pair<,>.Right))!;
                var pair = Expression.New(constructor, [left, rightRow], leftProperty, rightProperty);

                // WHY: DefaultIfEmpty belongs after the actual correlated candidates. A separately
                // retained sentinel multiplies placeholders even when every role has one real match.
                var empty = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.DefaultIfEmpty),
                    [right.ElementType],
                    right.Expression);

                var collection = Expression.Lambda(
                    typeof(Func<,>).MakeGenericType(
                        flat.ElementType,
                        typeof(IEnumerable<>).MakeGenericType(right.ElementType)),
                    empty,
                    left);

                var joined = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.SelectMany),
                    [flat.ElementType, right.ElementType, pairType],
                    flat.Expression,
                    Expression.Quote(collection),
                    Expression.Quote(Expression.Lambda(pair, left, rightRow)));

                flat = root.Provider.CreateQuery(joined);
                var next = Expression.Parameter(pairType, "observedPlanPair");

                foreach (var existing in _rows.Keys.ToArray())
                {
                    _rows[existing] = Replace(_rows[existing], current, Expression.Property(next, leftProperty));
                }

                _rows[item] = Expression.Property(next, rightProperty);
                current = next;
            }

            _flat = current;
            var groupedIdentity = Replace(identity, row, BaseRow);
            var grouped = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.GroupBy),
                [flat.ElementType, identity.Type],
                flat.Expression,
                Expression.Quote(Expression.Lambda(groupedIdentity, _flat)));

            Grouped = root.Provider.CreateQuery(grouped);
            Group = Expression.Parameter(Grouped.ElementType, "observedPlanGroup");
            Key = Expression.Property(Group, nameof(IGrouping<,>.Key));
        }

        private Expression BaseRow => _rows[_basis];

        internal bool HasObserved { get; }
        internal IQueryable Grouped { get; }
        internal ParameterExpression Group { get; }
        internal Expression Key { get; }

        internal Expression Lower(
            Expression expression
        ) => new Aggregates(this).Visit(expression)!;

        private void Add(
            MySqlGraphObservedRelation.QueryRoot actual,
            Expression expression
        )
        {
            if (!_relations.TryGetValue(actual.Relation, out var root))
            {
                root = new Root(expression, actual.Relation);
                _relations.Add(actual.Relation, root);
                _ordered.Add(root);
            }

            _roots.TryAdd(expression, root);

            if (actual.Inputs is not null
                && root.Flags.All(flag => !SameFlag(flag, actual)))
            {
                if (root.Flags.Count == 2)
                {
                    throw Invalid("An observed private occurrence exceeded its direct and canonical native inputs.");
                }

                root.Flags.Add(actual);
            }
        }

        private static bool SameFlag(
            MySqlGraphObservedRelation.QueryRoot left,
            MySqlGraphObservedRelation.QueryRoot right
        ) => ReferenceEquals(left.Inputs, right.Inputs)
            && left.Uses.SequenceEqual(right.Uses);

        private bool Known(
            Expression expression
        ) => MySqlGraphObservedRelation.TryQueryRoot(expression, out _)
            || _roots.ContainsKey(expression)
            || _external.Any(root => ReferenceEquals(root.Expression, expression));

        private bool ObservedSequence(
            Expression expression
        )
        {
            if (Known(expression))
            {
                return true;
            }

            return expression is MethodCallExpression call
                && call.Method.DeclaringType == typeof(Queryable)
                && call.Method.Name is nameof(Queryable.Where)
                    or nameof(Queryable.Select)
                    or nameof(Queryable.OrderBy)
                    or nameof(Queryable.OrderByDescending)
                    or nameof(Queryable.ThenBy)
                    or nameof(Queryable.ThenByDescending)
                && ObservedSequence(call.Arguments[0]);
        }

        private Sequence ReadSequence(
            Expression expression
        )
        {
            if (MySqlGraphObservedRelation.TryQueryRoot(expression, out var actual))
            {
                var root = _relations[actual.Relation];
                var row = _rows[root];
                Expression predicate = Present(root, row);

                if (actual.Inputs is not null)
                {
                    var index = root.Flags.FindIndex(flag => SameFlag(flag, actual));
                    var carrier = (IEntityType)actual.Relation.Layout.Fields[0].Carrier.DeclaringType;
                    var flag = carrier.FindProperty(
                        "ObservedInputMatch"
                        + index.ToString(CultureInfo.InvariantCulture))!;

                    predicate = Expression.AndAlso(predicate, MySqlGraphProjection.Property(row, flag));
                }

                return new Sequence(root, predicate, row);
            }

            if (_roots.TryGetValue(expression, out var known))
            {
                var row = _rows[known];

                return new Sequence(known, Present(known, row), row);
            }

            if (expression is not MethodCallExpression call
                || call.Method.DeclaringType != typeof(Queryable))
            {
                throw Invalid("The observed plan requires an exact declared query root and scalar query operators.");
            }

            var source = ReadSequence(call.Arguments[0]);

            switch (call.Method.Name)
            {
                case nameof(Queryable.Where):
                    var predicate = Apply(Lambda(call.Arguments[1]), source.Value);

                    return source with
                    {
                        Predicate = Expression.AndAlso(
                            source.Predicate,
                            new Rows(this).Visit(predicate)),
                    };
                case nameof(Queryable.Select):
                    return source with
                    {
                        Value = new Rows(this).Visit(
                            Apply(Lambda(call.Arguments[1]), source.Value)),
                    };
                case nameof(Queryable.OrderBy):
                case nameof(Queryable.OrderByDescending):
                case nameof(Queryable.ThenBy):
                case nameof(Queryable.ThenByDescending):
                    return source;
                default:
                    throw Invalid("The observed plan received an unsupported scalar sequence operator.");
            }
        }

        private static BinaryExpression Present(
            Root root,
            Expression row
        )
        {
            if (root.Relation is { } relation)
            {
                var carrier = (IEntityType)relation.Layout.Fields[0].Carrier.DeclaringType;
                var sequence = MySqlGraphProjection.Property(row, carrier.FindProperty("Sequence")!);

                return Expression.GreaterThan(sequence, Expression.Constant(0L));
            }

            return Expression.NotEqual(row, Expression.Constant(null, row.Type));
        }

        private MethodCallExpression Count(
            Sequence sequence
        )
        {
            if (sequence.Root.Relation is not { } relation)
            {
                throw Invalid("A physical observed count requires its actual immutable sequence owner.");
            }

            var carrier = (IEntityType)relation.Layout.Fields[0].Carrier.DeclaringType;
            var ordinal = MySqlGraphProjection.Property(_rows[sequence.Root], carrier.FindProperty("Sequence")!);
            var filtered = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Where),
                [_flat.Type],
                Group,
                Expression.Lambda(sequence.Predicate, _flat));

            var selected = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Select),
                [_flat.Type, typeof(long)],
                filtered,
                Expression.Lambda(ordinal, _flat));

            var distinct = Expression.Call(typeof(Enumerable), nameof(Enumerable.Distinct), [typeof(long)], selected);

            return Expression.Call(typeof(Enumerable), nameof(Enumerable.LongCount), [typeof(long)], distinct);
        }

        private BinaryExpression Any(
            Sequence sequence
        ) => sequence.Root.Relation is not null
            ? Expression.GreaterThan(Count(sequence), Expression.Constant(0L))
            : Expression.GreaterThan(
                Expression.Call(
                    typeof(Enumerable),
                    nameof(Enumerable.LongCount),
                    [_flat.Type],
                    Group,
                    Expression.Lambda(sequence.Predicate, _flat)),
                Expression.Constant(0L));

        private static bool Aggregate(
            MethodCallExpression call
        ) => call.Method.DeclaringType == typeof(Queryable)
            && call.Method.Name is nameof(Queryable.Any) or nameof(Queryable.LongCount) or nameof(Queryable.Single);

        private Sequence ReadAggregate(
            MethodCallExpression call
        )
        {
            var sequence = ReadSequence(call.Arguments[0]);

            if (call.Arguments.Count == 2)
            {
                sequence = sequence with
                {
                    Predicate = Expression.AndAlso(
                        sequence.Predicate,
                        new Rows(this).Visit(Apply(Lambda(call.Arguments[1]), sequence.Value))),
                };
            }

            return sequence;
        }

        private sealed class Discovery : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Discovery(
                Plan plan
            )
            {
                _plan = plan;
            }

            public override Expression? Visit(
                Expression? node
            )
            {
                if (node is not null
                    && MySqlGraphObservedRelation.TryQueryRoot(node, out var actual))
                {
                    _plan.Add(actual, node);

                    return node;
                }

                if (node is not null
                    && _plan._external.FirstOrDefault(root =>
                        ReferenceEquals(root.Expression, node)) is not null)
                {
                    if (!_plan._roots.ContainsKey(node))
                    {
                        var root = new Root(node, null);
                        _plan._roots.Add(node, root);
                        _plan._ordered.Add(root);
                    }

                    return node;
                }

                return base.Visit(node);
            }
        }

        private sealed class Aggregates : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Aggregates(
                Plan plan
            )
            {
                _plan = plan;
            }

            public override Expression? Visit(
                Expression? node
            ) => ReferenceEquals(node, _plan._identity)
                ? _plan.Key
                : base.Visit(node);

            protected override Expression VisitParameter(
                ParameterExpression node
            ) => true switch
            {
                _ when ReferenceEquals(node, _plan._base) && _plan.Key.Type == node.Type => _plan.Key,
                _ => true switch
                {
                    _ when ReferenceEquals(node, _plan._base) => throw Invalid(
                        "An observed aggregate cannot materialize its original Host owner."),
                    _ => node,
                },
            };

            protected override Expression VisitMember(
                MemberExpression node
            ) => ReferenceEquals(
                node.Expression,
                _plan._base)
                ? OwnerScalar(node)
                : base.VisitMember(node);

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Method.DeclaringType == typeof(EF)
                    && node.Method.Name == nameof(EF.Property)
                    && ReferenceEquals(node.Arguments[0], _plan._base)
                    && _plan.Key.Type != _plan._base.Type)
                {
                    return OwnerScalar(node);
                }

                if (!Aggregate(node)
                    || !_plan.ObservedSequence(node.Arguments[0]))
                {
                    return base.VisitMethodCall(node);
                }

                var sequence = _plan.ReadAggregate(node);

                if (node.Method.Name == nameof(Queryable.Single))
                {
                    var filtered = Expression.Call(
                        typeof(Enumerable),
                        nameof(Enumerable.Where),
                        [_plan._flat.Type],
                        _plan.Group,
                        Expression.Lambda(sequence.Predicate, _plan._flat));

                    var selected = Expression.Call(
                        typeof(Enumerable),
                        nameof(Enumerable.Select),
                        [_plan._flat.Type, sequence.Value.Type],
                        filtered,
                        Expression.Lambda(sequence.Value, _plan._flat));

                    // WHY: The surrounding unique physical count gates this scalar; MIN only transports
                    // that sole native value through duplicate rows introduced by the other endpoint.
                    return Expression.Call(typeof(Enumerable), nameof(Enumerable.Min), [sequence.Value.Type], selected);
                }

                return node.Method.Name == nameof(Queryable.Any)
                    ? _plan.Any(sequence)
                    : _plan.Count(sequence);
            }

            private Expression OwnerScalar(
                Expression expression
            )
            {
                if (_plan.Key.Type == _plan._base.Type)
                {
                    return Replace(expression, _plan._base, _plan.Key);
                }

                var value = Replace(expression, _plan._base, _plan.BaseRow);
                var selected = Expression.Call(
                    typeof(Enumerable),
                    nameof(Enumerable.Select),
                    [_plan._flat.Type, value.Type],
                    _plan.Group,
                    Expression.Lambda(value, _plan._flat));

                return Expression.Call(typeof(Enumerable), nameof(Enumerable.Min), [value.Type], selected);
            }
        }

        private sealed class Rows : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Rows(
                Plan plan
            )
            {
                _plan = plan;
            }

            protected override Expression VisitParameter(
                ParameterExpression node
            ) => ReferenceEquals(node, _plan._base)
                ? _plan.BaseRow
                : node;

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Method.DeclaringType == typeof(Queryable)
                    && node.Method.Name == nameof(Queryable.Any)
                    && _plan.ObservedSequence(node.Arguments[0]))
                {
                    return _plan.ReadAggregate(node)
                        .Predicate;
                }

                return base.VisitMethodCall(node);
            }
        }

        private sealed class Root
        {
            public Root(
                Expression expression,
                MySqlGraphObservedRelation? relation
            )
            {
                Expression = expression;
                Relation = relation;
                Flags = [];
                Candidates = [];
            }

            internal Expression Expression { get; }
            internal MySqlGraphObservedRelation? Relation { get; set; }
            internal List<MySqlGraphObservedRelation.QueryRoot> Flags { get; }
            internal List<Expression> Candidates { get; }
        }

        private sealed class CandidateCollector : ExpressionVisitor
        {
            private readonly Plan _plan;

            public CandidateCollector(
                Plan plan
            )
            {
                _plan = plan;
            }

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (Aggregate(node)
                    && _plan.ObservedSequence(node.Arguments[0]))
                {
                    var sequence = _plan.ReadAggregate(node);

                    foreach (var root in _plan._ordered.Skip(1))
                    {
                        var used = new MissingRows([_plan._rows[root]]);
                        used.Visit(sequence.Predicate);

                        if (used.Found)
                        {
                            root.Candidates.Add(sequence.Predicate);
                        }
                    }

                    return node;
                }

                return base.VisitMethodCall(node);
            }
        }

        private sealed class AvailableRows : ExpressionVisitor
        {
            private readonly IReadOnlyList<Expression> _unavailable;

            public AvailableRows(
                IReadOnlyList<Expression> unavailable
            )
            {
                _unavailable = unavailable;
            }

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Type == typeof(bool))
                {
                    var missing = new MissingRows(_unavailable);
                    missing.Visit(node);

                    if (missing.Found)
                    {
                        return Expression.Constant(true);
                    }
                }

                return base.VisitMethodCall(node);
            }

            protected override Expression VisitBinary(
                BinaryExpression node
            )
            {
                if (node.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse)
                {
                    return base.VisitBinary(node);
                }

                var missing = new MissingRows(_unavailable);
                missing.Visit(node);

                return missing.Found
                    ? Expression.Constant(true)
                    : base.VisitBinary(node);
            }
        }

        private sealed class MissingRows : ExpressionVisitor
        {
            private readonly IReadOnlyList<Expression> _unavailable;

            public MissingRows(
                IReadOnlyList<Expression> unavailable
            )
            {
                _unavailable = unavailable;
            }

            internal bool Found { get; private set; }

            public override Expression? Visit(
                Expression? node
            )
            {
                Found |= _unavailable.Any(item => ReferenceEquals(item, node));

                return base.Visit(node);
            }
        }

        private sealed record Sequence(
            Root Root,
            Expression Predicate,
            Expression Value
        );
    }

    private sealed class Substitution : ExpressionVisitor
    {
        private readonly Expression _original;
        private readonly Expression _replacement;

        public Substitution(
            Expression original,
            Expression replacement
        )
        {
            _original = original;
            _replacement = replacement;
        }

        public override Expression? Visit(
            Expression? node
        ) => ReferenceEquals(node, _original)
            ? _replacement
            : base.Visit(node);
    }

    /// <summary>Supplies transparent native join members; no row pair is materialized by a final projection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Pair<TLeft, TRight>
    {
        public Pair(
            TLeft left,
            TRight right
        )
        {
            Left = left;
            Right = right;
        }

        public TLeft Left { get; }
        public TRight Right { get; }
    }
}
