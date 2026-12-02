namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns native original identity, direction and undirected endpoint symmetry.</summary>
internal static partial class MySqlGraphOriginalIdentity
{
    /// <summary>Gets the existing mapped representation of one structural direction.</summary>
    internal static GraphConstantValue KindConstant(
        GraphSourceDescriptor source,
        EdgeKind kind
    ) => source.Roles.Single(role => role.Kind is GraphRoleKind.EdgeKind
                && role.Name == kind.ToString())
            .Constant
        ?? throw Unqualified("A mapped structural kind has no declared native constant.");

    /// <summary>Builds both native direction predicates using the actual mapped discriminator.</summary>
    internal static (Expression Directed, Expression Undirected) Kinds(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (source.EdgeKind is not { } property)
        {
            return (Expression.Constant(descriptor.Kind is not GraphKind.Undirected),
                Expression.Constant(descriptor.Kind is GraphKind.Undirected));
        }

        var value = MySqlGraphProjection.Property(row, property);

        return (Match(EdgeKind.Directed), Match(EdgeKind.Undirected));

        Expression Match(
            EdgeKind kind
        ) => MySqlGraphProjection.Equal(
            value,
            MySqlGraphProjection.Parameter(
                KindConstant(source, kind)
                    .Value,
                property.ClrType));
    }

    /// <summary>Projects a unique native structural kind, preserving unknown or ambiguous values as absent.</summary>
    internal static Expression Kind(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        Expression row
    )
    {
        var predicates = Kinds(descriptor, source, row);
        var directed = Expression.Convert(Expression.Constant(EdgeKind.Directed), typeof(EdgeKind?));
        var undirected = Expression.Convert(Expression.Constant(EdgeKind.Undirected), typeof(EdgeKind?));

        return Expression.Condition(
            Expression.NotEqual(predicates.Directed, predicates.Undirected),
            Expression.Condition(predicates.Directed, directed, undirected),
            Expression.Constant(null, typeof(EdgeKind?)));
    }

    /// <summary>Matches complete named or structural identities through the caller's actual current roots.</summary>
    private static Expression Same(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    )
    {
        if (descriptor.IsMultigraph)
        {
            return GraphRelationalCanonicalIdentity.Equal(first.Key!, left, second.Key!, right);
        }

        var firstKinds = Kinds(descriptor, first, left);
        var secondKinds = Kinds(descriptor, second, right);
        var forward = Expression.AndAlso(
            EqualEndpoint(descriptor, first.SourceKey!, left, second.SourceKey!, right, currentRoot),
            EqualEndpoint(descriptor, first.TargetKey!, left, second.TargetKey!, right, currentRoot));

        var reverse = Expression.AndAlso(
            EqualEndpoint(descriptor, first.SourceKey!, left, second.TargetKey!, right, currentRoot),
            EqualEndpoint(descriptor, first.TargetKey!, left, second.SourceKey!, right, currentRoot));

        // WHY: Structural direction participates in simple identity. Only undirected identities
        // equate reversed endpoints; separate directed and undirected edges may coexist.
        return Expression.OrElse(
            Expression.AndAlso(Expression.AndAlso(firstKinds.Directed, secondKinds.Directed), forward),
            Expression.AndAlso(
                Expression.AndAlso(firstKinds.Undirected, secondKinds.Undirected),
                Expression.OrElse(forward, reverse)));
    }

    /// <summary>Detects another physical original claiming the same full current logical identity.</summary>
    internal static Expression DifferentClaim(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor anchor,
        Expression row,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    )
    {
        Expression conflict = Expression.Constant(false);

        // WHY: DifferentClaim folds descriptor.Sources operands into the native expression tree in their current
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            var root = currentRoot(source);
            var other = Expression.Parameter(root.ElementType, "otherOriginal");
            var predicate = Expression.AndAlso(
                Same(descriptor, anchor, row, source, other, currentRoot),
                Expression.Not(MySqlGraphPhysicalIdentity.Same(anchor, row, source, other)));

            conflict = Expression.OrElse(
                conflict,
                MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, other)));
        }

        return conflict;
    }

    private static PrincipalJoin OrdinaryPrincipal(
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => (_, _, principal, name, body) =>
    {
        var root = currentRoot(principal);
        var row = Expression.Parameter(root.ElementType, name);

        return MySqlGraphSourceQuery.Any(root, Expression.Lambda(body(row), row));
    };

    private static PrincipalJoin ObservedPrincipal(
        GraphModelDescriptor descriptor,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    ) => (dependent, endpoint, principal, name, body) =>
    {
        var actual = dependent ?? throw Unqualified("An observed join requires its actual dependent occurrence.");
        var relation = observed(actual, endpoint);
        relation.RequireCurrent(relation.Frame, descriptor);

        if (!ReferenceEquals(relation.Layout.DependentSource, actual)
            || !ReferenceEquals(relation.Layout.Endpoint, endpoint)
            || !ReferenceEquals(relation.Layout.Source, principal))
        {
            throw Unqualified("An observed join differs from its actual dependent, endpoint or principal.");
        }

        var root = relation.Query;
        var original = Expression.Parameter(principal.Metadata.ClrType, name);
        var carrier = Expression.Parameter(root.ElementType, name + "Carrier");
        var predicate = MySqlGraphSourceQuery.RemapObserved(relation.Layout, original, carrier, body(original));

        return MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, carrier));
    };

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private delegate Expression PrincipalJoin(
        GraphSourceDescriptor? dependent,
        GraphKeyDescriptor endpoint,
        GraphSourceDescriptor principal,
        string name,
        Func<ParameterExpression, Expression> body
    );
}
