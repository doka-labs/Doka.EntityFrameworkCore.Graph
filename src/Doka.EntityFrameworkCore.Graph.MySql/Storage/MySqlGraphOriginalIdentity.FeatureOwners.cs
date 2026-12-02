namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphOriginalIdentity
{
    /// <summary>Matches explicitly mapped First/Second/Kind owner coordinates without a CLR comparison.</summary>
    internal static Expression FeatureOwner(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor owner,
        Expression ownerRow,
        GraphKeyDescriptor childKey,
        Expression featureRow,
        Func<GraphSourceDescriptor, IQueryable> currentRoot
    ) => FeatureOwnerCore(descriptor, owner, ownerRow, childKey, featureRow, OrdinaryPrincipal(currentRoot));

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

        var kind = GraphRelationalCanonicalIdentity.Component(childKey, [nameof(SimpleEdgeKey<>.Kind)]);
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
                nameof(SimpleEdgeKey<>.First),
                join),
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.TargetKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<>.Second),
                join));

        var reverse = Expression.AndAlso(
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.SourceKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<>.Second),
                join),
            EqualEndpointFeature(
                descriptor,
                owner,
                owner.TargetKey!,
                ownerRow,
                childKey,
                featureRow,
                nameof(SimpleEdgeKey<>.First),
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
}
