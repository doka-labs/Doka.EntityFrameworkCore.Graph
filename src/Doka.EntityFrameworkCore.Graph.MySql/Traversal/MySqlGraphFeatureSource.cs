namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Projects selected feature values through actual protected roots and complete native owner relations.
/// </summary>
/// <remarks>
/// The same IO component serves maintenance and future weighted or temporal consumers. It owns no
/// numeric, calendar, normalization or writer policy, and never materializes a Host entity.
/// </remarks>
internal sealed class MySqlGraphFeatureSource : IDisposable
{
    private readonly MySqlGraphMutationBoundary _cleanupBoundary;
    private readonly GraphExecutionScope _cleanupExecution;
    private readonly List<Cursor> _cursors = [];
    private readonly Dictionary<GraphSourceDescriptor, IReadOnlyList<GraphSourceDescriptor>> _owners = [];
    private readonly Dictionary<GraphSourceDescriptor, MySqlGraphWriteProtection.CurrentSource> _roots = [];
    private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
    private bool _disposed;

    internal MySqlGraphFeatureSource(
        MySqlGraphWriteProtection.MaintenanceScope scope
    )
    {
        _scope = scope;
        var frame = scope.Protection.Frame;

        // WHY: Cleanup must still release its actual owners after cancellation revokes forward scope access.
        _cleanupBoundary = frame.Boundary;
        _cleanupExecution = frame.Execution;
    }

    public void Dispose() => GraphReadCleanup.Throw(Release(null));

    /// <summary>
    /// Selects the finite declared value-source and owner/principal closure before protection acquisition.
    /// </summary>
    /// <remarks>
    /// This is metadata selection, not proof authority. Every returned source still requires its own
    /// actual protected read, including independent predicate dependencies qualified by the guard.
    /// </remarks>
    internal static IReadOnlyList<GraphSourceDescriptor> RequiredSources(
        GraphModelDescriptor descriptor
    )
    {
        List<GraphSourceDescriptor>? roots = null;

        // WHY: RequiredSources appends descriptor.Sources entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (HasValues(source))
            {
                roots ??= [];
                roots.Add(source);
            }
        }

        return roots is null
            ? Array.Empty<GraphSourceDescriptor>()
            : GraphSourceScope.RequiredSources(descriptor, roots);
    }

    /// <summary>Names actual selected value roles, excluding write declarations and query-only metadata.</summary>
    internal static bool HasValues(
        GraphSourceDescriptor source
    ) => GraphRelationalConfiguredValues.HasValues(source);

    /// <summary>Opens a bounded scan over actual root chunks, including opaque simple-owner chains.</summary>
    internal Cursor Open(
        GraphSourceDescriptor source
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return new Cursor(this, source);
    }

    private MySqlGraphWriteProtection.CurrentSource OpenRoot(
        GraphSourceDescriptor source
    )
    {
        return _scope.OpenFeatureSource(
            source,
            MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
            Participation(source));
    }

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
    private async ValueTask<object> ReadOwnerValueAsync(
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

        return values[0][0]
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The actual feature parent key is missing.");
    }

    /// <summary>
    /// Evaluates the selected read expressions in EF's narrow final projection for one real closed page.
    /// </summary>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var row = Expression.Parameter(page.Source.Metadata.ClrType, "featureValue");
        var width = roles.Count
            + (page.Source.Kind is GraphSourceKind.Edge
                ? 1
                : 0);

        var values = new Expression[width];

        // WHY: Role order is also the decoding layout; no Host payload or entity enters the result.
        for (var index = 0; index < roles.Count; index++)
        {
            var role = roles[index];
            var value = GraphRelationalFeatureProjection.Read(role, row);

            values[index] = value;
        }

        if (page.Source.Kind is GraphSourceKind.Edge)
        {
            values[roles.Count] = MySqlGraphOriginalIdentity.Kind(_scope.Protection.Descriptor, page.Source, row);
        }

        return ProjectScalarsAsync(page, row, values, cancellationToken);
    }

    /// <summary>Projects native scalar reads with the same typed shaping and complete page correspondence.</summary>
    /// <remarks>The final payload cell is the verified native ordinal; read indices remain unchanged.</remarks>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectScalarsAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        CancellationToken cancellationToken
    ) => ProjectScalarsCoreAsync(
        page,
        null,
        row,
        reads,
        null,
        cancellationToken);

    /// <summary>Projects this exact owner page with its actual borrowed published canonical populations.</summary>
    internal ValueTask<MySqlGraphRows<object?[]>> ProjectObservedScalarsAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(inputs);

        return ProjectScalarsCoreAsync(page, null, row, reads, inputs, cancellationToken);
    }

    private async ValueTask<MySqlGraphRows<object?[]>> ProjectScalarsCoreAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        int? selectedOrdinal,
        ParameterExpression row,
        IReadOnlyList<Expression> reads,
        MySqlGraphObservedRelation.ObservedQueryInputs? observedInputs,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var protection = _scope.Protection;
        await page
            .ObserveCanonicalAsync(cancellationToken)
            .ConfigureAwait(false);

        await page
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        var relation = page.NativeRelation;

        if (observedInputs is not null)
        {
            observedInputs.RequireCurrent(protection.Frame, protection.Descriptor);
            observedInputs.RequireOwnerPoints(relation);
            await observedInputs
                .ObserveAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        using var processing = protection.Frame.BeginNativeScalarObservation(cancellationToken);
        var query = PageQuery(page, selectedOrdinal);
        var expectedCount = selectedOrdinal.HasValue
            ? 1
            : page.Count;

        if (row.Type != query.ElementType)
        {
            throw new ArgumentException("The scalar row must have the actual protected source type.", nameof(row));
        }

        var ordinal = relation.Ordinal(row);
        var shaping = new MySqlGraphSourceQuery.ScalarProjection(
            ordinal,
            protection.Frame.Lease.Context.GetService<ITypeMappingSource>());

        var width = reads.Count;
        var values = new Expression[width + 1];

        for (var index = 0; index < reads.Count; index++)
        {
            values[index] = Expression.Convert(shaping.Shape(reads[index]), typeof(object));
        }

        // WHY: The native ordinal is consumed below and makes even a constant-only role payload
        // a fresh per-row array. EF's client-constant safety guard remains fully enabled.
        values[width] = Expression.Convert(ordinal, typeof(object));

        var selected = observedInputs is null
            ? MySqlGraphSourceQuery.Select<object?[]>(
                query,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row))
            : MySqlGraphObservedQueryPlan.Project(query, row, values, ordinal, observedInputs);

        if (protection.Frame.Execution.RemainingRetainedRecords is { } remaining
            && remaining < (long)expectedCount + 2)
        {
            throw protection.Frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var dependency = observedInputs is null
            ? MySqlGraphNativeReadDependency.FromPoints(relation)
            : MySqlGraphNativeReadDependency.FromObservedInputs(observedInputs);

        var result = await MySqlGraphRows<object?[]>
            .ReadDependencyAsync(
                selected,
                protection.Frame.Execution,
                checked(expectedCount + 1),
                dependency,
                processing,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            processing.RequireScalarCurrent(protection.Frame, cancellationToken);

            if (result is null
                || result.Count != expectedCount)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A protected feature page lost its complete native correspondence.");
            }

            for (var index = 0; index < result.Count; index++)
            {
                protection.Frame.Execution.AcquireTransition();

                if (result[index][width] is not int actual
                    || actual != (selectedOrdinal ?? index))
                {
                    throw new GraphMutationRejectedException(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        "A protected feature projection changed its actual native page ordinal.");
                }
            }

            // WHY: Finish this pending native observation before starting canonical observations;
            // owner/version-qualified disposal makes the outer using's fallback harmless.
            // ReSharper disable once DisposeOnUsingVariable
            processing.Dispose();
            await page
                .ObserveCanonicalAsync(cancellationToken)
                .ConfigureAwait(false);

            if (observedInputs is not null)
            {
                await observedInputs
                    .ObserveAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(result, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Captures selected direct origins through the same genuine native page membership.</summary>
    internal async ValueTask<MySqlGraphOrdinarySourceRead.Page> ProjectNativeAsync(
        MySqlGraphWriteProtection.CurrentPage page,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    )
    {
        var protection = _scope.Protection;
        await page
            .EnsureNativeRelationAsync(cancellationToken)
            .ConfigureAwait(false);

        using var query = MySqlGraphDirectQuery.CreateCurrent(page.CurrentView, properties, page.Count);

        var native = await MySqlGraphOrdinarySourceRead
            .OpenAsync(query, cancellationToken)
            .ConfigureAwait(false);

        if (native is not null
            && native.Count == page.Count)
        {
            return native;
        }

        var failure = new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            "A native origin projection lost its actual complete source page correspondence.");

        var cleanup = GraphReadCleanup.Capture(native, null);
        GraphReadCleanup.Throw(
            cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, failure, cleanup));

        throw failure;
    }

    /// <summary>Reconstructs stored UTC using the shared raw feature decoder.</summary>
    internal static DateTime StoredUtc(
        DateTime value
    ) => GraphRelationalFeatureDecoding.StoredUtc(value);

    internal static DateTime? StoredUtc(
        DateTime? value
    ) => GraphRelationalFeatureDecoding.StoredUtc(value);

    internal static GraphRecurrence StoredUtc(
        GraphRecurrence rule
    ) => GraphRelationalFeatureDecoding.StoredUtc(rule);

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

    private Exception? ReleaseSource(
        MySqlGraphWriteProtection.CurrentSource? source,
        Exception? primary
    )
    {
        if (source is null)
        {
            return primary;
        }

        var failure = source.Release(primary, _cleanupBoundary);
        _scope.RemoveSource(source);

        return failure;
    }

    /// <summary>Correlates a real closed page with its original complete protected native locator.</summary>
    internal IQueryable PageQuery(
        MySqlGraphWriteProtection.CurrentPage page,
        int? ordinal = null
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ReferenceEquals(page.Owner, _scope))
        {
            throw new InvalidOperationException("The current page belongs to another maintenance acquisition.");
        }

        var query = page.NativeRelation.Query;

        if (ordinal is not { } selected)
        {
            return query;
        }

        page.RequireRow(_scope, page[selected]);
        var row = Expression.Parameter(query.ElementType, "featurePoint");

        return MySqlGraphSourceQuery.Where(
            query,
            Expression.Lambda(
                Expression.Equal(
                    page.NativeRelation.Ordinal(row),
                    Expression.Constant(selected)),
                row));
    }

    /// <summary>Attempts every actual root cleanup while preserving the primary operation failure.</summary>
    internal Exception? Release(
        Exception? primary
    )
    {
        if (_disposed)
        {
            return primary;
        }

        _disposed = true;
        var failure = primary;

        while (_cursors.Count != 0)
        {
            failure = _cursors[0]
                .Release(failure);
        }

        foreach (var root in _roots.Values)
        {
            failure = root.Release(failure, _cleanupBoundary);
            _scope.RemoveSource(root);
        }

        failure = MySqlGraphMutationCleanup.Release(
            _cleanupBoundary,
            _cleanupExecution,
            _roots.Count + _owners.Count,
            failure);

        _roots.Clear();
        _owners.Clear();

        return failure;
    }

    private readonly record struct CanonicalParents(
        MySqlGraphWriteProtection.CurrentSource? Source,
        MySqlGraphNativeReadDependency Dependency
    );

    private readonly record struct EndpointValue(
        object? Value,
        CanonicalParents Parents
    );

    private readonly record struct OwnedPredicate(
        Expression Predicate,
        CanonicalParents Parents
    );

    /// <summary>
    /// Owns either one native root or bounded child roots selected from actual protected parent pages.
    /// </summary>
    /// <remarks>
    /// ReadAsync advances chunks automatically. Query consumers instead advance with MoveNextRootAsync
    /// and use only that chunk's CurrentQuery. No complete global SQL predicate is invented for an
    /// opaque converted owner, and no whole-graph key collection is retained.
    /// </remarks>
    internal sealed class Cursor : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly MySqlGraphFeatureSource _features;
        private readonly bool _ownerScan;
        private readonly GraphSourceDescriptor _source;
        private MySqlGraphWriteProtection.CurrentSource? _current;
        private bool _disposed;
        private bool _ended;
        private int _parentOrdinal;
        private MySqlGraphWriteProtection.CurrentPage? _parentPage;
        private Cursor? _parents;
        private MySqlGraphWriteProtection.CurrentPage? _publishedPage;
        private bool _started;

        internal Cursor(
            MySqlGraphFeatureSource features,
            GraphSourceDescriptor source
        )
        {
            _features = features;
            _source = source;
            _execution = features._scope.Protection.Frame.Execution;
            _ownerScan = features.RequiresOwnerScan(source);
            _execution.Retain(1);

            try
            {
                features._cursors.Add(this);
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Returns each actual source page once, retaining only the active owner chain.</summary>
        internal async ValueTask<MySqlGraphWriteProtection.CurrentPage?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

            try
            {
                while (true)
                {
                    _execution.Checkpoint(cancellationToken);

                    if (_current is null
                        && !await MoveNextRootAsync(cancellationToken)
                            .ConfigureAwait(false))
                    {
                        return null;
                    }

                    _publishedPage = await _current!
                        .ReadAsync(maximum, cancellationToken)
                        .ConfigureAwait(false);

                    if (_publishedPage is not null)
                    {
                        return _publishedPage;
                    }

                    GraphReadCleanup.Throw(ReleaseCurrent(null));
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(primary));

                throw;
            }
        }

        /// <summary>Advances one complete current root chunk after the preceding published page is disposed.</summary>
        internal async ValueTask<bool> MoveNextRootAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                _execution.Checkpoint(cancellationToken);

                if (_publishedPage is { IsDisposed: false })
                {
                    throw new InvalidOperationException("Dispose the current feature page before advancing its root.");
                }

                _publishedPage = null;
                GraphReadCleanup.Throw(ReleaseCurrent(null));

                if (_ended)
                {
                    return false;
                }

                if (!_ownerScan)
                {
                    if (_started)
                    {
                        _ended = true;

                        return false;
                    }

                    _started = true;
                    _current = _features.OpenRoot(_source);

                    return true;
                }

                _parents ??= _features.Open(
                    _features
                        .Owners(_source)[1]);

                while (true)
                {
                    _execution.Checkpoint(cancellationToken);

                    if (_parentPage is null
                        || _parentOrdinal == _parentPage.Count)
                    {
                        _parentPage?.Dispose();
                        _parentPage = null;
                        _parentOrdinal = 0;
                        var maximum = _execution.RemainingRetainedRecords is { } remaining
                            ? (int)Math.Max(1, Math.Min(MySqlGraphAdjacencyValidation.BatchSize, (remaining - 3) / 2))
                            : MySqlGraphAdjacencyValidation.BatchSize;

                        _parentPage = await _parents
                            .ReadAsync(maximum, cancellationToken)
                            .ConfigureAwait(false);

                        if (_parentPage is null)
                        {
                            _ended = true;

                            return false;
                        }
                    }

                    // WHY: Each opaque owner is bound through its actual model converter from one
                    // protected witness. Ancestor pages remain owned until the nested child finishes.
                    _current = await _features
                        .OpenOwnedAsync(
                            _source,
                            _parentPage,
                            _parentOrdinal++,
                            cancellationToken)
                        .ConfigureAwait(false);

                    return true;
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(primary));

                throw;
            }
        }

        /// <summary>Gets only the currently selected complete chunk; callers must first advance to it.</summary>
        internal IQueryable CurrentQuery()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return (_current ?? throw new InvalidOperationException("Advance to an actual feature root first."))
                .CurrentQuery();
        }

        private Exception? ReleaseCurrent(
            Exception? primary
        )
        {
            var current = _current;
            _current = null;

            if (current is null)
            {
                return primary;
            }

            var scope = _features._scope;
            var failure = current.Release(primary, _features._cleanupBoundary);
            scope.RemoveSource(current);

            return failure;
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_disposed)
            {
                return primary;
            }

            _disposed = true;
            var failure = ReleaseCurrent(primary);
            failure = GraphReadCleanup.Capture(_parentPage, failure);
            _parentPage = null;
            _publishedPage = null;
            failure = _parents?.Release(failure) ?? failure;
            _parents = null;
            _features._cursors.Remove(this);

            return GraphReadCleanup.Release(_execution, 1, failure);
        }
    }
}
