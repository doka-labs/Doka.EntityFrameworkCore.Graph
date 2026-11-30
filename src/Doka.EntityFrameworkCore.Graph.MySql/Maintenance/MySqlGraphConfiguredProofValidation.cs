namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Observes every selected current proof component without initializing or advancing storage.</summary>
/// <remarks>
/// An issue unit is one selected physical scalar per owner, one missing or multiply claimed private
/// owner, or one orphan private row. Nullable Host values and zero values retain their mapped meaning.
/// This observation cannot certify historical nonreuse or participation of every Host writer.
/// </remarks>
internal static class MySqlGraphConfiguredProofValidation
{
    /// <summary>Completes current mapped, source-private and global-private proof observations.</summary>
    internal static async ValueTask InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var descriptor = scope.Protection.Descriptor;

        if (descriptor.PrivateInstanceProofs is null
            && descriptor.Sources.All(source => !(source.PrivateProofs is not null
                || GraphPrivateProofSchema.HasMappedComponents(source))))
        {
            return;
        }

        var pass = new Pass<TGraphKey, TNodeKey, TEdgeKey>(scope, collector);
        await using var passDisposal = pass.ConfigureAwait(false);
        Exception? failure = null;

        try
        {
            await pass
                .InspectAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await pass
                .ReleaseAsync(failure)
                .ConfigureAwait(false));
    }

    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    /// <summary>Owns optional proof reads and observed populations through their actual cleanup.</summary>
    private sealed class Pass<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly MySqlGraphMutationBoundary _boundary;
        private readonly MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> _collector;
        private readonly GraphExecutionScope _execution;
        private readonly MySqlGraphFeatureSource _features;
        private readonly MySqlGraphObservedRelations _populations;
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private bool _released;

        internal Pass(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> collector
        )
        {
            _scope = scope;
            _collector = collector;
            _execution = scope.Protection.Frame.Execution;
            _boundary = scope.Protection.Frame.Boundary;
            _features = new MySqlGraphFeatureSource(scope);
            _populations = new MySqlGraphObservedRelations(scope);
        }

        /// <summary>Completes asynchronous ownership when no explicit primary-failure release already ran.</summary>
        public async ValueTask DisposeAsync() => GraphReadCleanup.Throw(
            await ReleaseAsync(null)
                .ConfigureAwait(false));

        internal async ValueTask InspectAsync(
            CancellationToken cancellationToken
        )
        {
            var descriptor = _scope.Protection.Descriptor;

            // WHY: InspectAsync walks descriptor.Sources in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
            {
                var source = descriptor.Sources[sourceIndex];

                if (GraphPrivateProofSchema.HasMappedComponents(source))
                {
                    await InspectMappedAsync(source, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (source.PrivateProofs is not null)
                {
                    await InspectPrivateAsync(GraphPrivateProofSchema.Bind(descriptor, source), cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (descriptor.PrivateInstanceProofs is not null)
            {
                await InspectPrivateAsync(GraphPrivateProofSchema.Bind(descriptor, null), cancellationToken)
                    .ConfigureAwait(false);
            }

            await _populations
                .ObserveAllAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask InspectMappedAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            var roles = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)
                .DistinctBy(role => role.Properties.Single()
                    .Metadata)
                .ToArray();

            using var current = _features.Open(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                using var values = await _features
                    .ProjectAsync(page, roles, cancellationToken)
                    .ConfigureAwait(false);

                for (var ordinal = 0; ordinal < page.Count; ordinal++)
                {
                    for (var component = 0; component < roles.Length; component++)
                    {
                        _execution.Checkpoint(cancellationToken);
                        _execution.AcquireTransition();
                        var property = roles[component]
                            .Properties[0].Metadata;

                        if (!property.IsNullable
                            && values[ordinal][component] is null)
                        {
                            Add(
                                page,
                                ordinal,
                                source.Kind is GraphSourceKind.Edge
                                    ? (EdgeKind?)values[ordinal][roles.Length]
                                    : null,
                                "A selected required Host proof component has no current value.");
                        }
                    }
                }
            }
        }

        private async ValueTask InspectPrivateAsync(
            GraphPrivateProofSchema.Binding binding,
            CancellationToken cancellationToken
        )
        {
            await _scope
                .RequireProofStorageAsync(binding, cancellationToken)
                .ConfigureAwait(false);

            using var stored = _scope.OpenProofSource(binding);

            if (binding.Owner is { } source)
            {
                if (source.Kind is GraphSourceKind.Edge)
                {
                    foreach (var endpoint in new[] { source.SourceKey!, source.TargetKey! })
                    {
                        if (endpoint.PrincipalSourcePath is not null)
                        {
                            await _populations
                                .GetAsync(_scope.CanonicalPrincipal(source, endpoint), cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                }

                using var domains = await MySqlGraphPrivateProofDomains
                    .OpenAsync(
                        _scope,
                        binding,
                        stored.Columns,
                        cancellationToken)
                    .ConfigureAwait(false);

                await InspectSourceToProofAsync(source, binding, stored, domains, cancellationToken)
                    .ConfigureAwait(false);

                await InspectProofToSourceAsync(source, binding, stored, domains, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var count = 0L;
                using var cursor = stored.OpenCursor();

                while (true)
                {
                    using var page = await cursor
                        .ReadAsync(PageSize(), cancellationToken)
                        .ConfigureAwait(false);

                    if (page is null)
                    {
                        break;
                    }

                    count = checked(count + page.Count);
                    InspectPrivateComponents(page, binding, cancellationToken);
                }

                if (count != 1)
                {
                    _collector.Add(
                        GraphValidationCode.VersionProof,
                        count == 0
                            ? "The configured instance private proof owner is missing or uninitialized."
                            : "The configured instance private proof has multiple current owners.");
                }
            }
        }

        private MySqlGraphObservedRelation Principal(
            GraphSourceDescriptor owner,
            GraphKeyDescriptor endpoint
        ) => _populations.Require(_scope.CanonicalPrincipal(owner, endpoint));

        private async ValueTask InspectSourceToProofAsync(
            GraphSourceDescriptor source,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphWriteProtection.PrivateProofSource stored,
            MySqlGraphPrivateProofDomains domains,
            CancellationToken cancellationToken
        )
        {
            var projection = MySqlGraphPrivateProofAddressAgreement.CreateObserved(
                _scope.Protection.Descriptor,
                source,
                binding,
                _scope.Protection.GraphKey,
                Principal);

            using var current = _features.Open(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                await page
                    .EnsureNativeRelationAsync(cancellationToken)
                    .ConfigureAwait(false);

                using var inputs = MySqlGraphObservedRelation.ObservedQueryInputs.FromOwner(
                    _scope.Protection.Frame,
                    _scope.Protection.Binding,
                    page.NativeRelation,
                    source.Kind is GraphSourceKind.Edge
                        ? new[] { source.SourceKey!, source.TargetKey! }
                            .Where(endpoint => endpoint.PrincipalSourcePath is not null)
                            .Select(endpoint => Principal(source, endpoint))
                            .ToArray()
                        : []);

                using var values = await _features
                    .ProjectObservedScalarsAsync(
                        page,
                        projection.Row,
                        projection.Reads,
                        inputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                for (var ordinal = 0; ordinal < page.Count; ordinal++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();
                    var actual = values[ordinal];
                    var kind = projection.Kind is { } kindIndex
                        ? (EdgeKind?)actual[kindIndex]
                        : null;

                    var forward = actual[projection.Forward] is true;
                    var reverse = kind is EdgeKind.Undirected
                        && projection.Reverse is { } reverseIndex
                        && actual[reverseIndex] is true;

                    if ((projection.Kind is not null && kind is null)
                        || (!forward && !reverse))
                    {
                        Add(
                            page,
                            ordinal,
                            kind,
                            "A current private proof address has no unique complete native principal or kind.");

                        continue;
                    }

                    // WHY: Native owner operands preserve converter and collation semantics; model values
                    // cannot be decoded and re-encoded to manufacture an equivalent private address.
                    using var point = await MySqlGraphPrivateProofOwnerRead
                        .OpenObservedAsync(
                            _scope,
                            _features,
                            stored,
                            domains,
                            page,
                            ordinal,
                            forward,
                            reverse,
                            Principal,
                            cancellationToken)
                        .ConfigureAwait(false);

                    using var answers = await stored
                        .ReadGroupsAsync([point.Group], cancellationToken)
                        .ConfigureAwait(false);

                    var count = answers?.Count ?? 0;

                    if (count != 1)
                    {
                        Add(
                            page,
                            ordinal,
                            kind,
                            count == 0
                                ? "A current source owner has no initialized configured private proof row."
                                : "A current source owner has multiple configured private proof rows.");
                    }
                }
            }
        }

        private async ValueTask InspectProofToSourceAsync(
            GraphSourceDescriptor source,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphWriteProtection.PrivateProofSource stored,
            MySqlGraphPrivateProofDomains domains,
            CancellationToken cancellationToken
        )
        {
            using var cursor = stored.OpenCursor();

            while (true)
            {
                using var page = await cursor
                    .ReadAsync(PageSize(), cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                for (var ordinal = 0; ordinal < page.Count; ordinal++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();
                    var present = false;
                    using var owners = _features.Open(source);

                    while (!present
                        && await owners
                            .MoveNextRootAsync(cancellationToken)
                            .ConfigureAwait(false))
                    {
                        var participation = Participation(source, owners.CurrentQuery());
                        present = await MySqlGraphPrivateProofMembership
                            .ExistsObservedAsync(
                                _scope,
                                binding,
                                domains,
                                page,
                                ordinal,
                                false,
                                participation,
                                Principal,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (!present
                            && source.Kind is GraphSourceKind.Edge
                            && !_scope.Protection.Descriptor.IsMultigraph)
                        {
                            present = await MySqlGraphPrivateProofMembership
                                .ExistsObservedAsync(
                                    _scope,
                                    binding,
                                    domains,
                                    page,
                                    ordinal,
                                    true,
                                    participation,
                                    Principal,
                                    cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }

                    if (!present)
                    {
                        _collector.Add(
                            GraphValidationCode.VersionProof,
                            "A configured private proof row has no current participating source owner.");
                    }
                }

                InspectPrivateComponents(page, binding, cancellationToken);
            }
        }

        private static LambdaExpression Participation(
            GraphSourceDescriptor source,
            IQueryable participating
        )
        {
            var candidate = Expression.Parameter(source.Metadata.ClrType, "privateProofOwner");
            var owner = Expression.Parameter(source.Metadata.ClrType, "participatingProofOwner");
            Expression match = Expression.Constant(true);

            // WHY: The feature cursor also carries inherited and atomic owner participation. Its exact
            // physical locator narrows the inverse read without exporting a naked auxiliary table root.
            var locatorProperties = MySqlGraphSourceQuery.Locator(source);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var propertyIndex = 0; propertyIndex < locatorProperties.Count; propertyIndex++)
            {
                var property = locatorProperties[propertyIndex];

                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(candidate, property),
                        MySqlGraphProjection.Property(owner, property)));
            }

            return Expression.Lambda(
                MySqlGraphSourceQuery.Any(participating, Expression.Lambda(match, owner)),
                candidate);
        }

        private void InspectPrivateComponents(
            MySqlGraphPhysicalSource.Page page,
            GraphPrivateProofSchema.Binding binding,
            CancellationToken cancellationToken
        )
        {
            for (var ordinal = 0; ordinal < page.Count; ordinal++)
            {
                // WHY: Report binding.Components validation issues in traversal order through the existing bounded
                // collector.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var component = 0; component < binding.Components.Count; component++)
                {
                    _execution.Checkpoint(cancellationToken);
                    _execution.AcquireTransition();

                    if (page.IsNull(ordinal, binding.Components[component], _scope.Protection.Frame))
                    {
                        _collector.Add(
                            GraphValidationCode.VersionProof,
                            "A selected required private proof component has no current value.");
                    }
                }
            }
        }

        private void Add(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            EdgeKind? kind,
            string message
        ) => _collector.Add(GraphValidationCode.VersionProof, message, _collector.Target(page, ordinal, kind));

        private int PageSize() => _execution.RemainingRetainedRecords is { } remaining
            ? (int)Math.Max(1, Math.Min(MySqlGraphAdjacencyValidation.BatchSize, (remaining - 4) / 3))
            : MySqlGraphAdjacencyValidation.BatchSize;

        internal async ValueTask<Exception?> ReleaseAsync(
            Exception? failure
        )
        {
            if (_released)
            {
                return failure;
            }

            // WHY: The explicit failure-preserving release and await-using completion share one owner.
            _released = true;
            failure = _features.Release(failure);
            var cleanup = await GraphReadCleanup
                .CaptureAsync(_populations, null)
                .ConfigureAwait(false);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(_boundary, failure, cleanup);
        }
    }
}
