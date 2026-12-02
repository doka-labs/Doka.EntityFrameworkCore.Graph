namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphFeatureSource
{
    /// <summary>
    /// Selects one exact owned parent witness before paging a child, independently of CLR key equality.
    /// </summary>
    internal async ValueTask<MySqlGraphWriteProtection.CurrentSource> OpenOwnedAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? selected = null
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        parent.RequireRow(_scope, parent[ordinal]);

        var owners = Owners(source);

        if (owners.Count < 2
            || !ReferenceEquals(owners[1], parent.Source))
        {
            throw new InvalidOperationException("A feature cursor requires its actual declared parent source.");
        }

        var child = Expression.Parameter(source.Metadata.ClrType, "feature");
        await parent
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        var owner = PageQuery(parent, ordinal);
        var principal = Expression.Parameter(owner.ElementType, "featureOwner");
        var ownerRole = GraphSourceScope.OwnerRole(source);
        var parents = new CanonicalParents(null, MySqlGraphNativeReadDependency.FromPoints(parent.NativeRelation));
        MySqlGraphWriteProtection.CurrentSource? current = null;

        try
        {
            Expression predicate;

            if (RequiresAtomicOwner(parent.Source, ownerRole.KeyBinding))
            {
                var image = await AtomicSimpleAsync(ownerRole.KeyBinding!, child, parent, ordinal, cancellationToken)
                    .ConfigureAwait(false);

                predicate = image.Predicate;
                parents = image.Parents;
            }
            else
            {
                predicate = Match(source, child, parent.Source, principal);
            }

            var participation = Expression.Lambda(
                MySqlGraphSourceQuery.Any(owner, Expression.Lambda(predicate, principal)),
                child);

            var nativeAddress = _scope.Protection.HasBoundedFeatures
                ? await _scope
                    .Protection
                    .AcquireFeatureOwnerRangeAsync(
                        source,
                        await ReadOwnerValueAsync(source, parent, ordinal, cancellationToken)
                            .ConfigureAwait(false),
                        cancellationToken)
                    .ConfigureAwait(false)
                : null;

            current = _scope.OpenFeatureSource(
                source,
                selected ?? MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
                participation,
                parents.Dependency,
                nativeAddress);

            if (parents.Source is { } canonical)
            {
                current.AttachCanonicalParent(canonical);
                parents = default;
            }

            return current;
        }
        catch (Exception primary)
        {
            var failure = ReleaseSource(current, primary);
            GraphReadCleanup.Throw(ReleaseSource(parents.Source, failure));

            throw;
        }
    }

    /// <summary>Decodes an actual parent key only from its current native-backed owner page.</summary>
    private async ValueTask<GraphSourceKey> ReadOwnerValueAsync(
        GraphSourceDescriptor child,
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        var protection = _scope.Protection;
        var key = GraphSourceScope.OwnerRole(child)
            .KeyBinding!;

        if (parent.Source.Kind is GraphSourceKind.Edge
            && !protection.Descriptor.IsMultigraph)
        {
            using var endpoints = await protection
                .ReadOriginalEndpointsAsync(parent, parent[ordinal], cancellationToken)
                .ConfigureAwait(false);

            var first = MySqlGraphProjection.Compose(
                endpoints.From.Source.Key!,
                endpoints.From.Root.Components(endpoints.From.Source.Key!, endpoints.From.Values));

            var second = MySqlGraphProjection.Compose(
                endpoints.To.Source.Key!,
                endpoints.To.Root.Components(endpoints.To.Source.Key!, endpoints.To.Values));

            return GraphRelationalCanonicalIdentity.CreateSimpleKey(key.CanonicalType, first, second, endpoints.Kind);
        }

        var identity = GraphRelationalCanonicalIdentity.ParentKey(parent.Source)
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The selected feature parent has no complete canonical identity.");

        var row = Expression.Parameter(parent.Source.Metadata.ClrType, "actualFeatureOwner");
        using var values = await ProjectScalarsCoreAsync(
                parent,
                ordinal,
                row,
                [MySqlGraphProjection.ReadKey(identity, row)],
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return GraphSourceKey.FromTracked(
            identity.CanonicalType,
            values[0][0]
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The actual feature parent key is missing."));
    }

    private LambdaExpression? Participation(
        GraphSourceDescriptor source
    )
    {
        var chain = Owners(source);

        if (chain.Count == 1)
        {
            return null;
        }

        var parent = chain[1];
        var owner = Root(parent)
            .CurrentQuery();

        var principal = Expression.Parameter(owner.ElementType, "featureOwner");
        var child = Expression.Parameter(source.Metadata.ClrType, "feature");
        var predicate = Match(source, child, parent, principal);

        // WHY: A child without GraphKey inherits the full protected parent scope through EXISTS;
        // a naked auxiliary table root is never the participating feature population.
        return Expression.Lambda(
            MySqlGraphSourceQuery.Any(
                owner,
                Expression.Lambda(predicate, principal)),
            child);
    }

    private MySqlGraphWriteProtection.CurrentSource Root(
        GraphSourceDescriptor source
    )
    {
        if (_roots.TryGetValue(source, out var current))
        {
            return current;
        }

        var execution = _scope.Protection.Frame.Execution;
        execution.Retain(1);

        try
        {
            current = OpenRoot(source);
            _roots.Add(source, current);

            return current;
        }
        catch
        {
            execution.Release(1);

            throw;
        }
    }

    private IReadOnlyList<GraphSourceDescriptor> Owners(
        GraphSourceDescriptor source
    )
    {
        if (_owners.TryGetValue(source, out var chain))
        {
            return chain;
        }

        var execution = _scope.Protection.Frame.Execution;
        execution.Retain(1);

        try
        {
            chain = GraphSourceScope.Resolve(_scope.Protection.Descriptor, source);
            _owners.Add(source, chain);

            return chain;
        }
        catch
        {
            execution.Release(1);

            throw;
        }
    }

    private Expression Match(
        GraphSourceDescriptor child,
        Expression row,
        GraphSourceDescriptor parent,
        Expression owner
    )
    {
        var role = GraphSourceScope.OwnerRole(child);

        var match = MySqlGraphCanonicalIdentity.FeatureOwner(
            _scope.Protection.Descriptor,
            parent,
            owner,
            role,
            row,
            source => Root(source)
                .CurrentQuery());

        if (child.GraphKey is { } childScope
            && parent.GraphKey is { } parentScope)
        {
            match = Expression.AndAlso(
                match,
                GraphRelationalCanonicalIdentity.Equal(childScope, row, parentScope, owner));
        }

        return match;
    }
}
