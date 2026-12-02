namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphOriginalIdentity
{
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
        if (descriptor.Sources.All(source => !ReferenceEquals(source, firstSource))
            || descriptor.Sources.All(source => !ReferenceEquals(source, secondSource)))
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
        GraphSourceKey typedValue,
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
                    typedValue.Split(principal.Key!)));

            return MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, row));
        }

        return MySqlGraphProjection.EqualComponents(
            endpoint,
            original,
            typedValue.Split(endpoint));
    }
}
