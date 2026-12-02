namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Shares one native occurrence per observed population across a closed scalar or filter plan.</summary>
internal static partial class MySqlGraphObservedQueryPlan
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
