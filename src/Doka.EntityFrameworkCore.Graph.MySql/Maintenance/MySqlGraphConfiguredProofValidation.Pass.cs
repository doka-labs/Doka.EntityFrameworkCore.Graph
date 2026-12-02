namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphConfiguredProofValidation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    /// <summary>Owns optional proof reads and observed populations through their actual cleanup.</summary>
    private sealed partial class Pass<TGraphKey, TNodeKey, TEdgeKey> : IAsyncDisposable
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

        internal async Task InspectAsync(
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

        private async Task InspectMappedAsync(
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

        private async Task InspectPrivateAsync(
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

        private MySqlGraphObservedRelation[] EdgePrincipals(
            GraphSourceDescriptor source
        ) => source.Kind is GraphSourceKind.Edge
            ? new[] { source.SourceKey!, source.TargetKey! }
                .Where(endpoint => endpoint.PrincipalSourcePath is not null)
                .Select(endpoint => Principal(source, endpoint))
                .ToArray()
            : [];

        // WHY: Agreement cells carry the CLR types of their projected expressions; EF Core and ADO.NET exchange them as
        // object.
        /// <summary>Reads the owner's kind and address agreement; false when no complete agreement holds.</summary>
        private static bool TryAgreement(
            MySqlGraphPrivateProofAddressAgreement.Projection projection,
            object?[] actual,
            out EdgeKind? kind,
            out bool forward,
            out bool reverse
        )
        {
            kind = projection.Kind is { } kindIndex
                ? (EdgeKind?)actual[kindIndex]
                : null;

            forward = actual[projection.Forward] is true;
            reverse = kind is EdgeKind.Undirected
                && projection.Reverse is { } reverseIndex
                && actual[reverseIndex] is true;

            return !((projection.Kind is not null && kind is null)
                || (!forward && !reverse));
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
