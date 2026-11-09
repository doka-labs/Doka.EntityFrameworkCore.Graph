namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns native original identity, direction and undirected endpoint symmetry.</summary>
internal static class MySqlGraphOriginalIdentity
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
    internal static Expression Same(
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

    /// <summary>Matches explicitly mapped First/Second/Kind owner coordinates without a CLR comparison.</summary>
    internal static Expression FeatureOwner(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphKeyDescriptor childKey,
        Expression featureRow,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => FeatureOwnerCore(descriptor, owner, ownerRow, childKey, featureRow, OrdinaryPrincipal(currentRoot));

    /// <summary>Matches complete simple-owner coordinates through actual observed endpoint relations.</summary>
    internal static Expression FeatureOwnerObserved(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphKeyDescriptor childKey,
        Expression featureRow,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    ) => FeatureOwnerCore(descriptor, owner, ownerRow, childKey, featureRow, ObservedPrincipal(descriptor, observed));

    private static BinaryExpression FeatureOwnerCore(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphKeyDescriptor childKey,
        Expression featureRow,
        PrincipalJoin join
    )
    {
        if (childKey.Components.Count != owner.SourceKey!.Components.Count + owner.TargetKey!.Components.Count + 1)
        {
            throw Unqualified("Correlated simple owners require complete First, Second and Kind coordinates.");
        }

        var kind = GraphRelationalCanonicalIdentity.Component(childKey, [nameof(SimpleEdgeKey<int>.Kind)]);
        var featureKind = MySqlGraphProjection.Component(kind, featureRow);
        var directed = FeatureKind(EdgeKind.Directed);
        var undirected = FeatureKind(EdgeKind.Undirected);
        var parentKinds = Kinds(descriptor, owner, ownerRow);
        var forward = Expression.AndAlso(
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.SourceKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<int>.First),
                join),
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.TargetKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<int>.Second),
                join));

        var reverse = Expression.AndAlso(
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.SourceKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<int>.Second),
                join),
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.TargetKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<int>.First),
                join));

        return Expression.AndAlso(
            Expression.NotEqual(parentKinds.Directed, parentKinds.Undirected),
            Expression.OrElse(
                Expression.AndAlso(Expression.AndAlso(parentKinds.Directed, directed), forward),
                Expression.AndAlso(
                    Expression.AndAlso(parentKinds.Undirected, undirected),
                    Expression.OrElse(forward, reverse))));

        Expression FeatureKind(
            EdgeKind value
        )
        {
            var expected = MySqlGraphProjection.Parameter(value, typeof(EdgeKind));

            return kind.Literal is not null
                ? MySqlGraphProjection.EqualLiterals(featureKind, expected)
                : MySqlGraphProjection.Equal(featureKind, expected);
        }
    }

    /// <summary>Matches the actual complete typed simple owner using native parent predicates.</summary>
    internal static Expression FeatureOwnerValue(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphRelationalCanonicalIdentity.SimpleParts value,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    )
    {
        var kinds = Kinds(descriptor, owner, ownerRow);
        var forward = Expression.AndAlso(
            EqualEndpointValue(descriptor, owner.SourceKey!, ownerRow, value.First, currentRoot),
            EqualEndpointValue(descriptor, owner.TargetKey!, ownerRow, value.Second, currentRoot));

        Expression match;

        if (value.Kind is EdgeKind.Undirected)
        {
            var reverse = Expression.AndAlso(
                EqualEndpointValue(descriptor, owner.SourceKey!, ownerRow, value.Second, currentRoot),
                EqualEndpointValue(descriptor, owner.TargetKey!, ownerRow, value.First, currentRoot));

            match = Expression.AndAlso(kinds.Undirected, Expression.OrElse(forward, reverse));
        }
        else
        {
            match = Expression.AndAlso(kinds.Directed, forward);
        }

        return Expression.AndAlso(Expression.NotEqual(kinds.Directed, kinds.Undirected), match);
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

    /// <summary>Shares complete native endpoint equality, including principal joins and literal families.</summary>
    internal static Expression EqualEndpoint(
        GraphModelDescriptor descriptor,
        GraphKeyDescriptor first,
        Expression left,
        GraphKeyDescriptor second,
        Expression right,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => EqualEndpointCore(
        descriptor,
        null,
        first,
        left,
        null,
        second,
        right,
        OrdinaryPrincipal(currentRoot));

    /// <summary>Uses genuine observed relations for exact endpoint occurrences in the same equality core.</summary>
    internal static Expression EqualEndpointObserved(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor firstSource,
        GraphKeyDescriptor first,
        Expression left,
        GraphSourceDescriptor secondSource,
        GraphKeyDescriptor second,
        Expression right,
        Func<GraphSourceDescriptor, GraphKeyDescriptor, MySqlGraphObservedRelation> observed
    )
    {
        if (!descriptor.Sources.Any(source => ReferenceEquals(source, firstSource))
            || !descriptor.Sources.Any(source => ReferenceEquals(source, secondSource)))
        {
            throw Unqualified("Observed endpoint equality requires actual sources from this graph definition.");
        }

        return EqualEndpointCore(
            descriptor,
            firstSource,
            first,
            left,
            secondSource,
            second,
            right,
            ObservedPrincipal(descriptor, observed));
    }

    private static Expression EqualEndpointCore(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor? firstSource,
        GraphKeyDescriptor first,
        Expression left,
        GraphSourceDescriptor? secondSource,
        GraphKeyDescriptor second,
        Expression right,
        PrincipalJoin join
    )
    {
        if (first.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = descriptor.Sources.Single(source => source.Path == first.PrincipalSourcePath);

            return join(
                firstSource,
                first,
                principal,
                "leftEndpoint",
                row =>
                    Expression.AndAlso(
                        GraphRelationalEndpointMembership.Match(first, principal, left, row),
                        EqualEndpointCore(
                            descriptor,
                            principal,
                            principal.Key!,
                            row,
                            secondSource,
                            second,
                            right,
                            join)));
        }

        if (second.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = descriptor.Sources.Single(source => source.Path == second.PrincipalSourcePath);

            return join(
                secondSource,
                second,
                principal,
                "rightEndpoint",
                row =>
                    Expression.AndAlso(
                        GraphRelationalEndpointMembership.Match(second, principal, right, row),
                        GraphRelationalCanonicalIdentity.Equal(first, left, principal.Key!, row)));
        }

        return GraphRelationalCanonicalIdentity.Equal(first, left, second, right);
    }

    private static Expression EqualEndpointFeature(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor dependent,
        GraphKeyDescriptor endpoint,
        Expression original,
        GraphKeyDescriptor childKey,
        Expression feature,
        string prefix,
        PrincipalJoin join
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = descriptor.Sources.Single(source => source.Path == endpoint.PrincipalSourcePath);

            return join(
                dependent,
                endpoint,
                principal,
                "featurePrincipal",
                row =>
                    Expression.AndAlso(
                        GraphRelationalEndpointMembership.Match(endpoint, principal, original, row),
                        EqualEndpointFeature(
                            descriptor,
                            principal,
                            principal.Key!,
                            row,
                            childKey,
                            feature,
                            prefix,
                            join)));
        }

        Expression predicate = Expression.Constant(true);

        // WHY: EqualEndpointFeature folds endpoint.Components operands into the native expression tree in their
        // current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < endpoint.Components.Count; index++)
        {
            var component = endpoint.Components[index];
            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalCanonicalIdentity.Equal(
                    component,
                    original,
                    GraphRelationalCanonicalIdentity.Component(childKey, component.Path, prefix),
                    feature));
        }

        return predicate;
    }

    private static Expression EqualEndpointValue(
        GraphModelDescriptor descriptor,
        GraphKeyDescriptor endpoint,
        Expression original,
        object typedValue,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var principal = descriptor.Sources.Single(source => source.Path == endpoint.PrincipalSourcePath);
            var root = currentRoot(principal);
            var row = Expression.Parameter(root.ElementType, "ownerValuePrincipal");
            var predicate = Expression.AndAlso(
                GraphRelationalEndpointMembership.Match(endpoint, principal, original, row),
                MySqlGraphProjection.EqualComponents(
                    principal.Key!,
                    row,
                    MySqlGraphProjection.Split(principal.Key!, typedValue)));

            return MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, row));
        }

        return MySqlGraphProjection.EqualComponents(
            endpoint,
            original,
            MySqlGraphProjection.Split(endpoint, typedValue));
    }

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
