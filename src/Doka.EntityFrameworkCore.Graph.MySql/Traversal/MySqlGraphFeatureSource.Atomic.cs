namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphFeatureSource
{
    private static bool IsAtomicSimple(
        GraphKeyDescriptor? key
    ) => key is { Components.Count: 1 }
        && key.Components[0].Path.Count == 0
        && key.CanonicalType.IsGenericType
        && key.CanonicalType.GetGenericTypeDefinition() == typeof(SimpleEdgeKey<>);

    private bool RequiresAtomicOwner(
        GraphSourceDescriptor parent,
        GraphKeyDescriptor? key
    ) => parent.Kind is GraphSourceKind.Edge && !_scope.Protection.Descriptor.IsMultigraph && IsAtomicSimple(key);

    private bool RequiresOwnerScan(
        GraphSourceDescriptor source
    )
    {
        var owners = Owners(source);

        for (var index = 0; index + 1 < owners.Count; index++)
        {
            if (RequiresAtomicOwner(
                owners[index + 1],
                GraphSourceScope.OwnerRole(owners[index])
                    .KeyBinding))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Binds an opaque converted simple key from one exact protected owner's typed native witnesses.
    /// </summary>
    private async ValueTask<OwnedPredicate> AtomicSimpleAsync(
        GraphKeyDescriptor childKey,
        Expression child,
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        var protection = _scope.Protection;
        var parents = new CanonicalParents(null, MySqlGraphNativeReadDependency.FromPoints(parent.NativeRelation));

        try
        {
            var row = Expression.Parameter(parent.Source.Metadata.ClrType, "atomicSimpleOwner");
            var fromKey = parent.Source.SourceKey!;
            var toKey = parent.Source.TargetKey!;
            var kind = MySqlGraphOriginalIdentity.Kind(protection.Descriptor, parent.Source, row);
            using var witnesses = await ProjectScalarsCoreAsync(
                    parent,
                    ordinal,
                    row,
                    [Direct(fromKey), Direct(toKey), kind],
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            var first = witnesses[0][0];
            var second = witnesses[0][1];

            if (fromKey.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var endpoint = await ReadEndpointAsync(parent, ordinal, fromKey, parents, cancellationToken)
                    .ConfigureAwait(false);

                first = endpoint.Value;
                parents = endpoint.Parents;
            }

            if (toKey.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var endpoint = await ReadEndpointAsync(parent, ordinal, toKey, parents, cancellationToken)
                    .ConfigureAwait(false);

                second = endpoint.Value;
                parents = endpoint.Parents;
            }

            if (witnesses[0][2] is not EdgeKind actualKind
                || first is null
                || second is null)
            {
                return new OwnedPredicate(Expression.Constant(false), parents);
            }

            protection.Frame.Execution.AcquireTransition();
            var forward = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                childKey.CanonicalType,
                first,
                second,
                actualKind);

            var match = MySqlGraphProjection.EqualComponents(
                childKey,
                child,
                MySqlGraphProjection.Split(childKey, forward));

            // WHY: Native equality binds the complete opaque key through its actual converter;
            // the shared simple identity authority permits reversal only for an actual U edge.
            if (actualKind is EdgeKind.Undirected)
            {
                var reverse = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                    childKey.CanonicalType,
                    second,
                    first,
                    actualKind);

                match = Expression.OrElse(
                    match,
                    MySqlGraphProjection.EqualComponents(
                        childKey,
                        child,
                        MySqlGraphProjection.Split(childKey, reverse)));
            }

            return new OwnedPredicate(match, parents);

            Expression Direct(
                GraphKeyDescriptor endpoint
            ) => endpoint.BindingKind is GraphEndpointBindingKind.Direct
                ? MySqlGraphProjection.ReadKey(endpoint, row)
                : Expression.Constant(null, typeof(object));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(ReleaseSource(parents.Source, primary));

            throw;
        }
    }

    private async ValueTask<EndpointValue> ReadEndpointAsync(
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        GraphKeyDescriptor endpoint,
        CanonicalParents parents,
        CancellationToken cancellationToken
    )
    {
        var purpose = _scope.CanonicalPrincipal(parent.Source, endpoint);
        var owner = PageQuery(parent, ordinal);
        var edge = Expression.Parameter(owner.ElementType, "canonicalEndpointOwner");
        var principal = Expression.Parameter(purpose.Source.Metadata.ClrType, "canonicalEndpoint");
        var participation = Expression.Lambda(
            MySqlGraphSourceQuery.Any(
                owner,
                Expression.Lambda(
                    GraphRelationalEndpointMembership.Match(endpoint, purpose.Source, edge, principal),
                    edge)),
            principal);

        MySqlGraphWriteProtection.CurrentSource? current = null;

        try
        {
            current = _scope.OpenCanonicalPrincipal(
                purpose,
                MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(purpose.Source),
                participation,
                parents.Dependency);

            var page = await current
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            object? value = null;
            var dependency = parents.Dependency;

            if (page is not null)
            {
                if (page.NativePage.Capacity < 2)
                {
                    var execution = _scope.Protection.Frame.Execution;

                    throw execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                }

                if (page.Count != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.SourceIdentityConflict,
                        "A canonical endpoint resolves to multiple actual Host principal rows.");
                }

                var row = Expression.Parameter(page.Source.Metadata.ClrType, "canonicalEndpointValue");
                using var values = await ProjectScalarsAsync(
                        page,
                        row,
                        [MySqlGraphProjection.ReadKey(purpose.Source.Key!, row)],
                        cancellationToken)
                    .ConfigureAwait(false);

                value = values[0][0];
                dependency = MySqlGraphNativeReadDependency.FromPoints(page.NativeRelation);
            }

            if (parents.Source is { } previous)
            {
                current.AttachCanonicalParent(previous);
            }

            return new EndpointValue(value, new CanonicalParents(current, dependency));
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(ReleaseSource(current, primary));

            throw;
        }
    }
}
