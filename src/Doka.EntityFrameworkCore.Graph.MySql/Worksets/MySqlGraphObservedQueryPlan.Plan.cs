namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphObservedQueryPlan
{
    private sealed partial class Plan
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

            DiscoverRoots(values, external, inputs);

            HasObserved = _relations.Count != 0;
            var current = Expression.Parameter(root.ElementType, "observedPlanBase");
            _rows.Add(basis, current);
            AddFutureRows(root);

            var tokens = _rows.ToDictionary(pair => pair.Key, pair => pair.Value);
            CollectCandidates(values);

            var (flat, last) = JoinRoots(root, current, tokens);
            _flat = last;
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

        private void DiscoverRoots(
            IReadOnlyList<Expression> values,
            IReadOnlyList<IQueryable> external,
            MySqlGraphObservedRelation.ObservedQueryInputs inputs
        )
        {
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
        }

        private void AddFutureRows(
            IQueryable root
        )
        {
            foreach (var item in _ordered.Skip(1))
            {
                var type = item.Relation?.Query.ElementType
                    ?? root.Provider.CreateQuery(item.Expression)
                        .ElementType;

                _rows.Add(item, Expression.Parameter(type, "observedFutureRoot"));
            }
        }

        private void CollectCandidates(
            IReadOnlyList<Expression> values
        )
        {
            var candidates = new CandidateCollector(this);

            // WHY: Visit the captured input expressions to collect candidate predicates before adding observed joins.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var valueIndex = 0; valueIndex < values.Count; valueIndex++)
            {
                var value = values[valueIndex];

                candidates.Visit(value);
            }
        }

        private (IQueryable Flat, ParameterExpression Current) JoinRoots(
            IQueryable root,
            ParameterExpression current,
            Dictionary<Root, Expression> tokens
        )
        {
            var flat = root;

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

            return (flat, current);
        }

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
    }
}
