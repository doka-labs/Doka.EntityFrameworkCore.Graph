namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads only detached mapped index scalars inside the caller's qualified native read view.</summary>
internal static class GraphNodeIndexSourceReader
{
    /// <summary>Transfers row ownership to the consumer without taking ownership of its read session.</summary>
    internal static async IAsyncEnumerable<GraphNodeIndexReadRow<TNodeKey>> ReadAsync<TNodeKey>(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphNodeIndexDescriptor index,
        GraphRelationalReadPlatform platform,
        GraphRelationalReadSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
        where TNodeKey : notnull
    {
        binding.ValidateReferenceAddress();

        if (!ReferenceEquals(binding.Context, session.Context)
            || binding.Descriptor.NodeKeyType != typeof(TNodeKey))
        {
            throw Invalid("An index population requires its original context and canonical node key type.");
        }

        var execution = session.Execution;
        var sources = Sources(binding.Descriptor, index);
        var identity = binding.Descriptor.Sources.Count(source =>
                source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            > 1
                ? GraphNodeIndexSourceIdentity<TNodeKey>.Create(binding, graphKey)
                : null;

        var dependencies = IndexDependencies(binding, index, sources, identity);
        await session
            .RequireReadViewAsync(dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);

        GraphRelationalNativeGraphDomains? domains = null;

        if (identity is not null)
        {
            await identity
                .QualifyAsync(session, platform, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            domains = await GraphRelationalNativeGraphDomains
                .OpenAsync(session, binding.Descriptor, graphKey, platform, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Each contribution keeps its captured source ordinal and opens its scalar cursor serially.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceOrdinal = 0; sourceOrdinal < sources.Length; sourceOrdinal++)
        {
            session.Validate(execution, cancellationToken);
            var source = sources[sourceOrdinal];
            var selected = index.Sources[sourceOrdinal];
            var query = Project(
                binding.Context,
                source,
                selected,
                graphKey,
                sourceOrdinal,
                domains,
                identity);

            var rows = GraphNodeIndexReadOperation.ReadInSessionAsync(
                session,
                execution,

                // WHY: Creating this enumerable performs no IO; its cursor owner forwards demand cancellation.
                _ => query.AsAsyncEnumerable(),
                projected =>
                {
                    execution.AcquireTransition();

                    return Snapshot(source, selected, projected, index);
                },
                cancellationToken);

            // WHY: The shared owner preserves mapping failures alongside cleanup failures and owns both role releases;
            // consumers own captured arrays and separately account any retained index storage.
            await foreach (var row in rows

                // WHY: Both iterators share the factory/demand token without allocating another linked token source.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return row;
            }
        }
    }

    /// <summary>Collects every Host root, filter and coordinate the index read and identity claims consume.</summary>
    private static GraphRelationalSourceDependencies IndexDependencies<TNodeKey>(
        GraphBinding binding,
        GraphNodeIndexDescriptor index,
        GraphSourceDescriptor[] sources,
        GraphNodeIndexSourceIdentity<TNodeKey>? identity
    )
        where TNodeKey : notnull
    {
        var dependencies = new GraphRelationalSourceDependencies(binding.Context.Model);

        if (identity is not null)
        {
            // WHY: A node outside this index can still make a conflicting graph identity claim.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < identity.Sources.Count; sourceIndex++)
            {
                var source = identity.Sources[sourceIndex];
                var structural = GraphRelationalSourceDependencies.CollectSource(source);

                // WHY: Qualify every native root consumed by the shared identity projection before opening a cursor.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var entity = 0; entity < structural.Count; entity++)
                {
                    dependencies.Add(structural[entity]);
                }

                dependencies.Visit(source.Key?.Read);
            }
        }

        // WHY: Preserve the descriptor source ordinals while qualifying only the selected index population.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceOrdinal = 0; sourceOrdinal < sources.Length; sourceOrdinal++)
        {
            var source = sources[sourceOrdinal];
            var selected = index.Sources[sourceOrdinal];
            var structural = GraphRelationalSourceDependencies.CollectSource(source);

            // WHY: Reuse the shared source/global-filter authority before adding index-only dependencies.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var entity = 0; entity < structural.Count; entity++)
            {
                dependencies.Add(structural[entity]);
            }

            dependencies.Visit(source.Key?.Read);
            dependencies.Visit(selected.Membership);
            dependencies.Visit(selected.SortKey?.Read);

            // WHY: Coordinate expressions can traverse mapped navigations and require their Host read views too.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var axis = 0; axis < selected.Coordinates.Count; axis++)
            {
                dependencies.Visit(selected.Coordinates[axis]);
            }
        }

        return dependencies;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Builds a native scalar projection while preserving graph and both membership predicates.</summary>
    internal static IQueryable<GraphNodeIndexReadRow<TNodeKey>> Project<TNodeKey>(
        DbContext context,
        GraphSourceDescriptor source,
        GraphNodeIndexSourceDescriptor selected,
        GraphInstanceKey graphKey,
        int sourceOrdinal,
        GraphRelationalNativeGraphDomains? domains,
        GraphNodeIndexSourceIdentity<TNodeKey>? identity = null
    )
        where TNodeKey : notnull
    {
        if (source.Key is not { } key
            || key.CanonicalType != typeof(TNodeKey))
        {
            throw Invalid("An index source requires its complete canonical node key.");
        }

        var root = identity?.Root(source) ?? GraphRelationalSourceQuery.Root(context, source, graphKey, domains);

        if (selected.Membership is { } membership)
        {
            root = GraphRelationalSourceQuery.Where(root, membership);
        }

        var row = Expression.Parameter(root.ElementType, "indexSource");
        var axes = new Expression[selected.Coordinates.Count];

        // WHY: Axis position is part of the qualified index contract, not property discovery order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < axes.Length; axis++)
        {
            axes[axis] = GraphRelationalProjection.Apply(selected.Coordinates[axis], row);
        }

        var sortValues = selected.SortKey is { } sort
            ? new Expression[sort.Components.Count]
            : [];

        // WHY: Capture model-typed components in canonical key order, leaving value conversion to EF.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < sortValues.Length; component++)
        {
            sortValues[component] = Expression.Convert(
                GraphRelationalProjection.Component(selected.SortKey!, component, row),
                typeof(object));
        }

        var constructor = typeof(GraphNodeIndexReadRow<TNodeKey>)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single();

        var native = identity?.Endpoint(key, row)
            ?? (GraphRelationalProjection.ReadKey(key, row), Expression.Constant(1));

        var projection = Expression.New(
            constructor,
            native.Key,
            Expression.Constant(sourceOrdinal),
            Expression.NewArrayInit(typeof(double), axes),
            Expression.NewArrayInit(typeof(object), sortValues),
            native.Claims);

        return GraphRelationalSourceQuery.Select<GraphNodeIndexReadRow<TNodeKey>>(
            root,
            Expression.Lambda(projection, row));
    }

    private static GraphSourceDescriptor[] Sources(
        GraphModelDescriptor definition,
        GraphNodeIndexDescriptor index
    )
    {
        var result = new GraphSourceDescriptor[index.Sources.Count];

        // WHY: Validate descriptor ownership before executing any source or interpreting source ordinals.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ordinal = 0; ordinal < result.Length; ordinal++)
        {
            var path = index.Sources[ordinal].SourcePath;
            var source = definition.Sources.SingleOrDefault(candidate => candidate.Path == path);

            if (source is null
                || source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                throw Invalid("An index source does not belong to the selected graph node population.");
            }

            result[ordinal] = source;
        }

        return result;
    }

    private static GraphNodeIndexReadRow<TNodeKey> Snapshot<TNodeKey>(
        GraphSourceDescriptor source,
        GraphNodeIndexSourceDescriptor selected,
        GraphNodeIndexReadRow<TNodeKey> row,
        GraphNodeIndexDescriptor index
    )
        where TNodeKey : notnull
    {
        if (row.NativeClaims > 1)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SourceIdentityConflict,
                "Different original rows claim the same complete graph node identity.");
        }

        if (row.NativeClaims is 0)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "An index participant has no current canonical node identity.");
        }

        if (row.Coordinates.Length != index.Dimensions)
        {
            throw Invalid("A projected index point differs from its declared dimension.");
        }

        // WHY: Reject invalid participating points before a process or database owner can publish them.
        foreach (var coordinate in row.Coordinates.AsSpan())
        {
            if (!double.IsFinite(coordinate))
            {
                throw Invalid("A participating index point has a nonfinite coordinate.");
            }
        }

        var key = source.Key!;
        var ownedKey = GraphRelationalProjection.Compose<TNodeKey>(
            key,
            GraphRelationalProjection.Split(key, row.Key));

        if (selected.SortKey is { } sort)
        {
            // WHY: EF may expose mutable scalar values; snapshot through their qualified model comparer.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var component = 0; component < row.SortValues.Length; component++)
            {
                var property = sort.Components[component].Property;

                row.SortValues[component] = property is not null
                    ? GraphRelationalProjection.Snapshot(property.Metadata, row.SortValues[component])
                    : sort.Components[component].NativeMapping is { } mapping
                        ? mapping.Comparer.Snapshot(row.SortValues[component])
                        : throw Invalid("A virtual index sort component has no qualified snapshot mapping.");

                if (row.SortValues[component] is null
                    && index.NullOrder is GraphNodeIndexNullOrder.Unspecified)
                {
                    throw Invalid("A participating ordered index key has no declared null order.");
                }
            }
        }

        // WHY: The raw projection row is exclusively owned until yield; reuse it instead of allocating
        // a second transport object for every indexed node after its key/components have been snapshotted.
        row.CaptureKey(ownedKey);

        return row;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);
}
