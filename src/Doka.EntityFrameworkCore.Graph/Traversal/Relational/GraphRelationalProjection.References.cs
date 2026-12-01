namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalProjection
{
    /// <summary>
    /// Binds complete reference ownership while leaving its instance key in the native expression tree.
    /// </summary>
    internal static Expression BoundGraphReference<TGraphKey>(
        GraphReference<TGraphKey> graph,
        Expression key
    )
        where TGraphKey : notnull
    {
        var domain = graph.Domain
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native reference projection requires its actual bound graph domain.");

        var constructor = typeof(GraphReference<TGraphKey>)
            .GetConstructors(
                BindingFlags.Instance
                | BindingFlags.NonPublic)
            .Single(candidate => candidate.GetParameters()
                    .Length
                == 2);

        return Expression.New(constructor, Parameter(domain, typeof(GraphReferenceDomain)), key);
    }

    /// <summary>Gets the explicitly mapped native value of one structural edge direction.</summary>
    internal static GraphConstantValue KindConstant(
        GraphSourceDescriptor source,
        EdgeKind kind
    ) => source.Roles.Single(role => role.Kind is GraphRoleKind.EdgeKind
                && role.Name == kind.ToString())
            .Constant
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.QualificationUndetermined,
            "A mapped structural kind has no declared native constant.");

    /// <summary>Interprets a configured Host direction value through its actual native comparison.</summary>
    internal static Expression EdgeKind(
        GraphSourceDescriptor source,
        Expression row,
        GraphKind graphKind
    )
    {
        if (source.EdgeKind is not { } property)
        {
            return Expression.Constant(
                graphKind is GraphKind.Undirected
                    ? Doka.Graph.EdgeKind.Undirected
                    : Doka.Graph.EdgeKind.Directed);
        }

        var native = Property(row, property);
        var directed = Equal(
            native,
            Parameter(
                KindConstant(
                        source,
                        Doka.Graph.EdgeKind.Directed)
                    .Value,
                property.ClrType));

        var undirected = Equal(
            native,
            Parameter(
                KindConstant(
                        source,
                        Doka.Graph.EdgeKind.Undirected)
                    .Value,
                property.ClrType));

        var invalid = Expression.Constant((EdgeKind)(-1));

        // WHY: A Host string/number is not an enum cast. Keep both comparisons on the native
        // column, and preserve invalid/ambiguous kinds for the shared structural-rule rejection.
        return Expression.Condition(
            directed,
            Expression.Condition(undirected, invalid, Expression.Constant(Doka.Graph.EdgeKind.Directed)),
            Expression.Condition(undirected, Expression.Constant(Doka.Graph.EdgeKind.Undirected), invalid));
    }

    internal static NewArrayExpression Locator(
        Expression row,
        IReadOnlyList<IProperty> properties
    ) => Expression.NewArrayInit(
        typeof(object),
        properties.Select(property =>
            Expression.Convert(Property(row, property), typeof(object))));

    /// <summary>
    /// Reduces reference/key member paths to their declared component expressions before EF translation.
    /// </summary>
    internal static Expression ReferencePredicate(
        LambdaExpression predicate,
        Type referenceType,
        IReadOnlyDictionary<string, Expression> members
    ) => new ReferenceMembers(predicate.Parameters[0], referenceType, members).Visit(predicate.Body);

    [UsedImplicitly]
    private static Expression Capture<T>(
        object? value
    )
    {
        var parameter = (T?)value;
        Expression<Func<T?>> capture = () => parameter;

        // WHY: A new compiler-generated closure belongs to this parameter position, even
        // when another position has the same value. Only the typed factory is cached.
        return capture.Body;
    }

    private sealed class Substitution : ExpressionVisitor
    {
        private readonly Expression _source;
        private readonly Expression _target;

        public Substitution(
            Expression source,
            Expression target
        )
        {
            _source = source;
            _target = target;
        }

        public override Expression? Visit(
            Expression? node
        ) => ReferenceEquals(node, _source)
            ? _target
            : base.Visit(node);
    }

    private sealed class ReferenceMembers : ExpressionVisitor
    {
        private readonly IReadOnlyDictionary<string, Expression> _members;
        private readonly ParameterExpression _parameter;
        private readonly Type _referenceType;

        public ReferenceMembers(
            ParameterExpression parameter,
            Type referenceType,
            IReadOnlyDictionary<string, Expression> members
        )
        {
            _parameter = parameter;
            _referenceType = referenceType;
            _members = members;
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            List<string> names = [];
            Expression? current = node;

            while (current is MemberExpression member)
            {
                names.Add(member.Member.Name);
                current = member.Expression;
            }

            if (ReferenceEquals(current, _parameter)
                && _parameter.Type == _referenceType)
            {
                names.Reverse();
                var path = string.Join(".", names);

                if (_members.TryGetValue(path, out var value))
                {
                    return value;
                }
            }

            return base.VisitMember(node);
        }
    }
}
