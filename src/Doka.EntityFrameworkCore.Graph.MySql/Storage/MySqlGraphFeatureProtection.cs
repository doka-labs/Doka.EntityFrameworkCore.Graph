namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns physical auxiliary closure independently of logical and ordinary B membership.</summary>
internal static class MySqlGraphFeatureProtection
{
    /// <summary>Acquires every actual physical owner and child range before publishing this closure.</summary>
    internal static ValueTask<Protection> AcquireAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphOperand,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        CancellationToken cancellationToken
    ) => Protection.AcquireAsync(frame, binding, graphOperand, requiredSources, cancellationToken);

    /// <summary>Creates a selected-source capability whose ranges are acquired only for actual owner inputs.</summary>
    internal static Protection Bounded(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphOperand
    )
        => Protection.Bounded(frame, binding, graphOperand);

    /// <summary>Resolves all native domains of one frozen auxiliary owner input, including real absence.</summary>
    internal static ValueTask<DomainResolution> ResolveDomainsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        object typedOwnerModel,
        CancellationToken cancellationToken
    ) => DomainResolution.ResolveAsync(frame, binding, source, typedOwnerModel, cancellationToken);

    private static object?[] Parts(
        GraphKeyDescriptor key,
        MySqlGraphPhysicalSource.Page page,
        int row
    )
    {
        var parts = new object?[key.Components.Count];

        for (var index = 0; index < parts.Length; index++)
        {
            var component = key.Components[index];
            parts[index] = component.Property is { } property
                ? MySqlGraphProjection.Snapshot(property.Metadata, page.Value(row, property.Metadata))
                : component.Literal!.Value;
        }

        return parts;
    }

    private static object?[] Snapshot(
        GraphKeyDescriptor key,
        object value
    )
    {
        var parts = MySqlGraphProjection.Split(key, value);

        for (var index = 0; index < parts.Length; index++)
        {
            var component = key.Components[index];
            parts[index] = component.Property is { } property
                ? MySqlGraphProjection.Snapshot(property.Metadata, parts[index])
                : GraphHostProofValueSnapshots.Snapshot(component.NativeMapping!.Comparer, parts[index]);
        }

        return parts;
    }

    private static void RequireBinding(
        MySqlGraphMutationScope frame,
        GraphBinding binding
    )
    {
        frame.Validate(frame.Execution.CancellationToken);

        if (!ReferenceEquals(frame.Binding, binding))
        {
            frame.RequireHostBinding(binding);
        }

        binding.Validate();
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains completed physical source closure on its original frame and canonical operand.</summary>
    internal sealed class Protection : IDisposable
    {
        private readonly object _graphOperand;
        private readonly Builder _owner;

        private Protection(
            Builder owner,
            object graphOperand
        )
        {
            _owner = owner;
            _graphOperand = graphOperand;
            Sources = Array.AsReadOnly(owner.Selected.ToArray());
        }

        internal bool IsBounded => _owner.IsBounded;

        /// <summary>Gets the immutable metadata closure; this exposes no rows or membership bits.</summary>
        internal IReadOnlyList<GraphSourceDescriptor> Sources { get; }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        internal static async ValueTask<Protection> AcquireAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            object graphOperand,
            IReadOnlyList<GraphSourceDescriptor> requiredSources,
            CancellationToken cancellationToken
        )
        {
            RequireBinding(frame, binding);
            var owner = new Builder(frame, binding);

            try
            {
                await owner
                    .ProtectAsync(graphOperand, requiredSources, cancellationToken)
                    .ConfigureAwait(false);

                return new Protection(owner, graphOperand);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        internal static Protection Bounded(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            object graphOperand
        )
        {
            RequireBinding(frame, binding);
            var owner = new Builder(frame, binding, bounded: true);

            try
            {
                owner.SelectSources(MySqlGraphFeatureSource.RequiredSources(binding.Descriptor));

                return new Protection(owner, graphOperand);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        internal ValueTask<MySqlGraphNativeProtectionRead.Prefix> AcquireOwnerRangeAsync(
            GraphSourceDescriptor source,
            object owner,
            CancellationToken cancellationToken
        )
            => _owner.AcquireOwnerRangeAsync(source, owner, _graphOperand, cancellationToken);

        internal ValueTask<IReadOnlyList<MySqlGraphNativeProtectionRead.Prefix>> AcquireParentRangesAsync(
            GraphSourceDescriptor child,
            object owner,
            CancellationToken cancellationToken
        )
            => _owner.AcquireParentRangesAsync(child, owner, _graphOperand, cancellationToken);

        internal ValueTask<object> PotentialSimpleOwnerAsync(
            GraphSourceDescriptor source,
            Type keyType,
            Func<IProperty, object?> value,
            CancellationToken cancellationToken
        )
            => _owner.PotentialSimpleOwnerAsync(source, keyType, value, _graphOperand, cancellationToken);

        /// <summary>Requires the actual prepared source and unchanged native owner, never a matching Boolean.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            object graphOperand
        )
        {
            _owner.RequireCurrent(frame, binding);

            if (!ReferenceEquals(graphOperand, _graphOperand)
                || !Sources.Any(candidate => ReferenceEquals(candidate, source)))
            {
                throw Invariant("The physical source does not belong to this actual prepared graph closure.");
            }
        }

        /// <summary>Borrows an opened range locator; an absent child range grants no table proof.</summary>
        internal MySqlGraphNativeLocator? TryRequireLocator(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            object graphOperand
        )
        {
            RequireCurrent(frame, binding, source, graphOperand);

            return _owner.FindLocator(source.Metadata);
        }

        /// <summary>Borrows the exact complete source scope, never a table-matching owner or point range.</summary>
        internal MySqlGraphNativeProtectionRead.Prefix? TryRequireScope(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            object graphOperand
        )
        {
            RequireCurrent(frame, binding, source, graphOperand);

            return _owner.FindScope(source);
        }

        /// <summary>Returns actual immutable owner metadata without treating it as participation evidence.</summary>
        internal IReadOnlyList<GraphSourceDescriptor> Chain(
            GraphSourceDescriptor source
        )
        {
            RequireCurrent(_owner.Frame, _owner.Binding, source, _graphOperand);

            return GraphSourceScope.Resolve(_owner.Binding.Descriptor, source);
        }

        internal Exception? Release(
            Exception? failure
        ) => _owner.Release(failure);
    }

    /// <summary>Owns all resolved domains and real native absence/range evidence until C has ended.</summary>
    internal sealed class DomainResolution : IDisposable
    {
        private readonly Builder _owner;
        private bool _invalidated;

        private DomainResolution(
            Builder owner,
            GraphSourceDescriptor source
        )
        {
            _owner = owner;
            Binding = owner.Binding;
            Source = source;
            Domains = Array.AsReadOnly(
                owner
                    .Domains
                    .Select(domain => domain.Value)
                    .ToArray());
        }

        /// <summary>Gets the actual definition whose native identity resolved these domains.</summary>
        internal GraphBinding Binding { get; }

        /// <summary>Gets the exact auxiliary source owning the frozen input.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets complete native-distinct canonical graph operands from the protected lookup.</summary>
        internal IReadOnlyList<object> Domains { get; }

        public void Dispose() => GraphReadCleanup.Throw(_owner.Release(null));

        /// <summary>Freezes the real mapped input before acquiring native parent and child closure.</summary>
        internal static async ValueTask<DomainResolution> ResolveAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            object typedOwnerModel,
            CancellationToken cancellationToken
        )
        {
            RequireBinding(frame, binding);
            _ = GraphSourceScope.Resolve(binding.Descriptor, source);
            var role = GraphSourceScope.OwnerRole(source);
            var key = role.KeyBinding ?? throw Invariant("An auxiliary source has no complete owner input.");
            var frozen = MySqlGraphProjection.Compose(key, Snapshot(key, typedOwnerModel));
            var owner = new Builder(frame, binding);

            try
            {
                // WHY: Protect the actual child input even when its parent is absent. A later
                // owned parent insertion cannot make a concurrently inserted child escape closure.
                await owner
                    .ProtectInputAsync(source, role, frozen, cancellationToken)
                    .ConfigureAwait(false);

                await owner
                    .ResolveAsync(source, frozen, cancellationToken)
                    .ConfigureAwait(false);

                return new DomainResolution(owner, source);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        /// <summary>Requires original closure provenance and lifetime after later owned data changes.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source
        )
        {
            if (_invalidated || !ReferenceEquals(Source, source))
            {
                throw Invariant("The native domain resolution is no longer available for this actual source.");
            }

            _owner.RequireCurrent(frame, binding);
        }

        /// <summary>Uses the shared final witness; no new baseline or cleanup-native probe is created.</summary>
        internal MySqlGraphHostProtectionRollback ReconcileRollback(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness
        )
        {
            _invalidated = true;

            if (_owner.IsDisposed
                || !ReferenceEquals(frame, _owner.Frame)
                || !ReferenceEquals(boundary, _owner.Frame.Boundary)
                || !boundary.HasQualifiedRollbackMarker
                || !boundary.MarkerRolledBack
                || !boundary.MarkerReleased
                || boundary.GatesReleased
                || boundary.CleanupFailures.Count != 0)
            {
                return MySqlGraphHostProtectionRollback.Unverified;
            }

            witness.RequireFor(frame);

            return witness is { Active: true, AddressFailure: null }
                ? MySqlGraphHostProtectionRollback.NativeLocksRetained
                : MySqlGraphHostProtectionRollback.Unverified;
        }
    }

    private sealed class Builder
    {
        private const int PageSize = 64;
        private readonly Dictionary<GraphSourceDescriptor, GraphSourceDescriptor[]> _children = [];
        private readonly List<Domain> _domains = [];
        private readonly List<MySqlGraphPhysicalSource.Range> _roots = [];
        private readonly List<GraphSourceDescriptor> _selected = [];
        private GraphKeyDescriptor? _domainKey;

        internal Builder(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            bool bounded = false
        )
        {
            IsBounded = bounded;
            Frame = frame;
            Binding = binding;
            frame.Execution.Retain(1);
        }

        internal MySqlGraphMutationScope Frame { get; }
        internal GraphBinding Binding { get; }
        internal bool IsDisposed { get; private set; }

        internal bool IsBounded { get; }
        internal IReadOnlyList<GraphSourceDescriptor> Selected => _selected;
        internal IReadOnlyList<Domain> Domains => _domains;

        internal MySqlGraphNativeLocator? FindLocator(
            IEntityType metadata
        )
        {
            // WHY: Return the retained locator only from a root with the same physical entity metadata.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < _roots.Count; index++)
            {
                var range = _roots[index];

                if (ReferenceEquals(range.Table.Metadata, metadata))
                {
                    return range.RequireLocator(Frame, metadata);
                }
            }

            return null;
        }

        internal MySqlGraphNativeProtectionRead.Prefix? FindScope(
            GraphSourceDescriptor source
        )
        {
            if (IsBounded)
            {
                return null;
            }

            var rootIndex = 0;

            // WHY: FindScope keeps the existing first-match or first-failure exit while walking _selected.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _selected.Count; index++)
            {
                var candidate = _selected[index];

                if (!OwnsScope(candidate))
                {
                    continue;
                }

                if (rootIndex >= _roots.Count)
                {
                    return null;
                }

                var range = _roots[rootIndex++];

                if (ReferenceEquals(candidate, source))
                {
                    return range.RequirePrefix(Frame, source.Metadata);
                }
            }

            return null;
        }

        private static bool OwnsScope(
            GraphSourceDescriptor source
        ) => source.OwnerPath is null || source.GraphKey?.Properties.Count > 0;

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(binding, Binding))
            {
                throw Invariant("The physical owner closure belongs to another actual frame or definition.");
            }

            RequireBinding(frame, binding);

            // WHY: Validate every retained physical root against the current mutation frame.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _roots.Count; index++)
            {
                _roots[index]
                    .RequireCurrent(frame);
            }
        }

        internal void SelectSources(
            IReadOnlyList<GraphSourceDescriptor> sources
        )
        {
            var selected = GraphSourceScope.RequiredSources(Binding.Descriptor, sources);

            // WHY: SelectSources appends selected entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                Frame.Execution.Retain(1);
                _selected.Add(selected[index]);
                _children.Add(
                    selected[index],
                    selected
                        .Where(child =>
                            StringComparer.Ordinal.Equals(child.OwnerPath, selected[index].Path))
                        .ToArray());
            }
        }

        internal async ValueTask<MySqlGraphNativeProtectionRead.Prefix> AcquireOwnerRangeAsync(
            GraphSourceDescriptor source,
            object owner,
            object graph,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(Frame, Binding);
            var role = GraphSourceScope.OwnerRole(source);
            var values = await KeyValuesAsync(source, role.KeyBinding!, owner, graph, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("The actual feature owner differs from its declared complete literal family.");

            var alternative = await AlternativeAsync(source, role.KeyBinding!, owner, graph, cancellationToken)
                .ConfigureAwait(false);

            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(Frame, source.Metadata, values, cancellationToken, alternative)
                .ConfigureAwait(false);

            AddRoot(range);
            await ChildrenAsync(source, range, graph, cancellationToken)
                .ConfigureAwait(false);

            return range.RequirePrefix(Frame, source.Metadata);
        }

        /// <summary>
        /// Resolves frozen source endpoints against actual native principals before a simple owner exists.
        /// </summary>
        internal async ValueTask<object> PotentialSimpleOwnerAsync(
            GraphSourceDescriptor source,
            Type keyType,
            Func<IProperty, object?> value,
            object graph,
            CancellationToken cancellationToken
        )
        {
            var from = await EndpointInputAsync(source.SourceKey!, value, graph, cancellationToken)
                .ConfigureAwait(false);

            var to = await EndpointInputAsync(source.TargetKey!, value, graph, cancellationToken)
                .ConfigureAwait(false);

            var kind = Binding.Descriptor.Kind is GraphKind.Undirected
                ? EdgeKind.Undirected
                : EdgeKind.Directed;

            if (source.EdgeKind is { } column)
            {
                var property = column.Metadata;
                var mapping = property.GetRelationalTypeMapping();
                var collation = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name)
                    ?.Collation;

                var selected = value(property);
                var directed = await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        mapping,
                        collation,
                        selected,
                        MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Directed)
                            .Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                var undirected = await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        mapping,
                        collation,
                        selected,
                        MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Undirected)
                            .Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (directed == undirected)
                {
                    throw Invariant("The potential simple owner has no unambiguous actual mapped edge kind.");
                }

                kind = directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected;
            }

            return MySqlGraphCanonicalIdentity.CreateSimpleKey(keyType, from, to, kind);
        }

        private async ValueTask<object> EndpointInputAsync(
            GraphKeyDescriptor endpoint,
            Func<IProperty, object?> value,
            object graph,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                var parts = endpoint
                    .Components
                    .Select(component => component.Property is { } property
                        ? value(property.Metadata)
                        : component.Literal!.Value)
                    .ToArray();

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchAsync(Frame, endpoint, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("The frozen endpoint differs from its declared complete native literal family.");
                }

                return MySqlGraphProjection.Compose(endpoint, parts);
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            var address = new Dictionary<IProperty, object?>();

            for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
            {
                address.Add(endpoint.PrincipalKey[index].Metadata, value(endpoint.DependentForeignKey[index].Metadata));
            }

            await AddScopeAsync(principal, graph, address, cancellationToken)
                .ConfigureAwait(false);

            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(Frame, principal.Metadata, address, cancellationToken)
                .ConfigureAwait(false);

            AddRoot(range);
            using var cursor = range.OpenCursor(Required(principal));
            using var page = await cursor
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count != 1)
            {
                throw new GraphReferenceException(
                    GraphReferenceRole.Node,
                    "A potential simple owner requires one actual canonical endpoint principal.");
            }

            return MySqlGraphProjection.Compose(principal.Key!, Parts(principal.Key!, page, 0));
        }

        internal async ValueTask<IReadOnlyList<MySqlGraphNativeProtectionRead.Prefix>> AcquireParentRangesAsync(
            GraphSourceDescriptor child,
            object owner,
            object graph,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(Frame, Binding);
            var parent = Declared(child.OwnerPath ?? throw Invariant("An affected feature has no parent."));
            var prefixes = new List<MySqlGraphNativeProtectionRead.Prefix>();
            await LookupAsync(
                    parent,
                    owner,
                    graph,
                    (page, _, operationCancellationToken) =>
                    {
                        Frame.Execution.Checkpoint(operationCancellationToken);

                        prefixes.Add(page.Range.RequirePrefix(Frame, parent.Metadata));

                        return ValueTask.CompletedTask;
                    },
                    cancellationToken,
                    retainRanges: true)
                .ConfigureAwait(false);

            return prefixes;
        }

        internal async ValueTask ProtectAsync(
            object graph,
            IReadOnlyList<GraphSourceDescriptor> sources,
            CancellationToken cancellationToken
        )
        {
            var selected = GraphSourceScope.RequiredSources(Binding.Descriptor, sources);

            // WHY: ProtectAsync appends selected entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                var source = selected[index];
                Frame.Execution.Retain(1);

                try
                {
                    _selected.Add(source);
                }
                catch
                {
                    Frame.Execution.Release(1);

                    throw;
                }

                _children.Add(
                    source,
                    selected
                        .Where(child =>
                            StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
                        .ToArray());
            }

            // WHY: Each mapped auxiliary scope has its own native input and empty-range
            // barrier, including when no parent currently participates in the graph.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _selected.Count; index++)
            {
                var source = _selected[index];

                if (!OwnsScope(source))
                {
                    continue;
                }

                var values = await ScopeAsync(source, graph, cancellationToken)
                    .ConfigureAwait(false);

                var range = await MySqlGraphPhysicalSource
                    .AcquireAsync(
                        Frame,
                        source.Metadata,
                        values,
                        cancellationToken)
                    .ConfigureAwait(false);

                AddRoot(range);
            }

            var rootIndex = 0;

            // WHY: ProtectAsync walks _selected in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _selected.Count; index++)
            {
                var source = _selected[index];

                if (OwnsScope(source))
                {
                    await ChildrenAsync(source, _roots[rootIndex++], graph, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private async ValueTask ChildrenAsync(
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Range range,
            object graph,
            CancellationToken cancellationToken
        )
        {
            if (!_children.TryGetValue(parent, out var children)
                || children.Length == 0)
            {
                return;
            }

            using var cursor = range.OpenCursor(Required(parent), Comparisons(parent));

            while (true)
            {
                using var page = await cursor
                    .ReadAsync(PageSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return;
                }

                for (var row = 0; row < page.Count; row++)
                {
                    foreach (var child in children)
                    {
                        var role = GraphSourceScope.OwnerRole(child);
                        var key = await OwnerAsync(parent, page, row, role.KeyBinding!, cancellationToken)
                            .ConfigureAwait(false);

                        if (key is null)
                        {
                            // The actual parent range also holds the missing principal/invalid kind.
                            // It cannot become a canonical parent during this native read phase.
                            continue;
                        }

                        var values = await KeyValuesAsync(child, role.KeyBinding!, key, graph, cancellationToken)
                            .ConfigureAwait(false);

                        if (values is null)
                        {
                            continue;
                        }

                        var alternative = await AlternativeAsync(
                                child,
                                role.KeyBinding!,
                                key,
                                graph,
                                cancellationToken)
                            .ConfigureAwait(false);

                        using var childRange = await MySqlGraphPhysicalSource
                            .AcquireAsync(
                                Frame,
                                child.Metadata,
                                values,
                                cancellationToken,
                                alternative)
                            .ConfigureAwait(false);

                        await ChildrenAsync(child, childRange, graph, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        internal async ValueTask ProtectInputAsync(
            GraphSourceDescriptor source,
            GraphRoleDescriptor role,
            object owner,
            CancellationToken cancellationToken
        )
        {
            var values = await KeyValuesAsync(source, role.KeyBinding!, owner, null, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invariant("The captured owner input differs from its actual declared literal family.");

            var alternative = await AlternativeAsync(source, role.KeyBinding!, owner, null, cancellationToken)
                .ConfigureAwait(false);

            AddRoot(
                await MySqlGraphPhysicalSource
                    .AcquireAsync(
                        Frame,
                        source.Metadata,
                        values,
                        cancellationToken,
                        alternative)
                    .ConfigureAwait(false));
        }

        internal async ValueTask ResolveAsync(
            GraphSourceDescriptor child,
            object value,
            CancellationToken cancellationToken
        )
        {
            var parent = Declared(child.OwnerPath ?? throw Invariant("The source has no actual declared owner."));
            await LookupAsync(
                    parent,
                    value,
                    null,
                    async (page, row, operationCancellationToken) =>
                    {
                        if (parent.GraphKey is { } scope)
                        {
                            await AddDomainAsync(scope, Parts(scope, page, row), operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                        else if (Binding.Descriptor.FixedInstanceKey is { } fixedGraph)
                        {
                            await AddFixedDomainAsync(fixedGraph,
                                    operationCancellationToken: operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            var parentRole = GraphSourceScope.OwnerRole(parent);
                            var next = MySqlGraphProjection.Compose(
                                parentRole.KeyBinding!,
                                Parts(
                                    parentRole.KeyBinding!,
                                    page,
                                    row));

                            await ResolveAsync(parent, next, operationCancellationToken)
                                .ConfigureAwait(false);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask LookupAsync(
            GraphSourceDescriptor parent,
            object value,
            object? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            if (parent.Kind is GraphSourceKind.Edge
                && !Binding.Descriptor.IsMultigraph)
            {
                var simple = MySqlGraphCanonicalIdentity.ReadSimpleKey(value);
                await SimpleLookupAsync(
                        parent,
                        simple.First,
                        simple.Second,
                        simple.Kind,
                        graph,
                        consume,
                        cancellationToken,
                        retainRanges)
                    .ConfigureAwait(false);

                if (simple.Kind is EdgeKind.Undirected
                    && await MySqlGraphNativeLiteralEquality
                        .CompareKeysAsync(
                            Frame,
                            parent.SourceKey!,
                            MySqlGraphProjection.Split(parent.SourceKey!, simple.First),
                            MySqlGraphProjection.Split(parent.SourceKey!, simple.Second),
                            cancellationToken)
                        .ConfigureAwait(false)
                    != 0)
                {
                    await SimpleLookupAsync(
                            parent,
                            simple.Second,
                            simple.First,
                            simple.Kind,
                            graph,
                            consume,
                            cancellationToken,
                            retainRanges)
                        .ConfigureAwait(false);
                }

                return;
            }

            var key = MySqlGraphCanonicalIdentity.ParentKey(parent)
                ?? throw Invariant("A physical parent lost its canonical key.");

            await DirectLookupAsync(
                    parent,
                    key,
                    value,
                    graph,
                    consume,
                    cancellationToken,
                    retainRanges)
                .ConfigureAwait(false);
        }

        private async ValueTask DirectLookupAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            object value,
            object? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            var values = await KeyValuesAsync(source, key, value, graph, cancellationToken)
                .ConfigureAwait(false);

            if (values is null)
            {
                return;
            }

            await ReadLookupRangeAsync(source, values, consume, retainRanges, cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask SimpleLookupAsync(
            GraphSourceDescriptor source,
            object from,
            object to,
            EdgeKind kind,
            object? graph,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken,
            bool retainRanges = false
        )
        {
            await EndpointAsync(
                    source.SourceKey!,
                    from,
                    graph,
                    async (first, firstGraph, operationCancellationToken) =>
                    {
                        await EndpointAsync(
                                source.TargetKey!,
                                to,
                                firstGraph,
                                async (second, secondGraph, callbackCancellationToken) =>
                                {
                                    var values = new Dictionary<IProperty, object?>(first);

                                    foreach (var pair in second)
                                    {
                                        await AddAsync(values, pair.Key, pair.Value, callbackCancellationToken)
                                            .ConfigureAwait(false);
                                    }

                                    if (source.EdgeKind is { } property)
                                    {
                                        await AddAsync(
                                                values,
                                                property.Metadata,
                                                MySqlGraphOriginalIdentity.KindConstant(source, kind)
                                                    .Value,
                                                callbackCancellationToken)
                                            .ConfigureAwait(false);
                                    }
                                    else if (Binding.Descriptor.Kind is GraphKind.Undirected
                                        != kind is EdgeKind.Undirected)
                                    {
                                        return;
                                    }

                                    await AddScopeAsync(source, secondGraph, values, callbackCancellationToken)
                                        .ConfigureAwait(false);

                                    await ReadLookupRangeAsync(source,
                                            values,
                                            consume,
                                            retainRanges,
                                            callbackCancellationToken)
                                        .ConfigureAwait(false);
                                },
                                operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Transfers only an actually acquired native range when its caller needs a reusable prefix.</summary>
        private async ValueTask ReadLookupRangeAsync(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> values,
            Func<MySqlGraphPhysicalSource.Page, int, CancellationToken, ValueTask> consume,
            bool retainRanges,
            CancellationToken cancellationToken
        )
        {
            var range = await MySqlGraphPhysicalSource
                .AcquireAsync(Frame, source.Metadata, values, cancellationToken)
                .ConfigureAwait(false);

            if (retainRanges)
            {
                AddRoot(range);
            }

            try
            {
                using var cursor = range.OpenCursor(Required(source), Comparisons(source));

                while (true)
                {
                    using var page = await cursor
                        .ReadAsync(PageSize, cancellationToken)
                        .ConfigureAwait(false);

                    if (page is null)
                    {
                        return;
                    }

                    for (var ordinal = 0; ordinal < page.Count; ordinal++)
                    {
                        await consume(page, ordinal, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (!retainRanges)
                {
                    range.Dispose();
                }
            }
        }

        private async ValueTask EndpointAsync(
            GraphKeyDescriptor endpoint,
            object value,
            object? graph,
            Func<Dictionary<IProperty, object?>, object?, CancellationToken, ValueTask> consume,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                var parts = Snapshot(endpoint, value);

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchAsync(Frame, endpoint, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    return;
                }

                var values = new Dictionary<IProperty, object?>();
                await AddMappedAsync(endpoint, parts, values, cancellationToken)
                    .ConfigureAwait(false);

                await consume(values, graph, cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            await DirectLookupAsync(
                    principal,
                    principal.Key!,
                    value,
                    graph,
                    async (page, row, operationCancellationToken) =>
                    {
                        var values = new Dictionary<IProperty, object?>();

                        for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                        {
                            values.Add(
                                endpoint.DependentForeignKey[index].Metadata,
                                page.Value(row, endpoint.PrincipalKey[index].Metadata));
                        }

                        var actualGraph = graph
                            ?? (principal.GraphKey is { } scope
                                ? MySqlGraphProjection.Compose(scope, Parts(scope, page, row))
                                : Binding.Descriptor.FixedInstanceKey);

                        await consume(values, actualGraph, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask<object?> OwnerAsync(
            GraphSourceDescriptor parent,
            MySqlGraphPhysicalSource.Page page,
            int row,
            GraphKeyDescriptor childKey,
            CancellationToken cancellationToken
        )
        {
            if (parent.Kind is not GraphSourceKind.Edge
                || Binding.Descriptor.IsMultigraph)
            {
                var key = MySqlGraphCanonicalIdentity.ParentKey(parent)
                    ?? throw Invariant("A physical parent lost its complete canonical key.");

                return MySqlGraphProjection.Compose(key, Parts(key, page, row));
            }

            var kind = true switch
            {
                _ when parent.EdgeKind is null => (EdgeKind?)(true switch
                {
                    _ when Binding.Descriptor.Kind is GraphKind.Undirected => EdgeKind.Undirected,
                    _ => EdgeKind.Directed,
                }),
                _ when page.Comparison(row, 0) == page.Comparison(row, 1) => (EdgeKind?)null,
                _ => (EdgeKind?)(true switch
                {
                    _ when page.Comparison(row, 0) => EdgeKind.Directed,
                    _ => EdgeKind.Undirected,
                }),
            };

            if (kind is null)
            {
                return null;
            }

            var from = await ReadEndpointAsync(parent.SourceKey!, page, row, cancellationToken)
                .ConfigureAwait(false);

            var to = await ReadEndpointAsync(parent.TargetKey!, page, row, cancellationToken)
                .ConfigureAwait(false);

            return from is null || to is null
                ? null
                : MySqlGraphCanonicalIdentity.CreateSimpleKey(childKey.CanonicalType, from, to, kind.Value);
        }

        private async ValueTask<object?> ReadEndpointAsync(
            GraphKeyDescriptor endpoint,
            MySqlGraphPhysicalSource.Page page,
            int row,
            CancellationToken cancellationToken
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                return MySqlGraphProjection.Compose(endpoint, Parts(endpoint, page, row));
            }

            var principal = Declared(endpoint.PrincipalSourcePath!);
            var values = new Dictionary<IProperty, object?>();

            for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
            {
                values.Add(
                    endpoint.PrincipalKey[index].Metadata,
                    page.Value(row, endpoint.DependentForeignKey[index].Metadata));
            }

            using var range = await MySqlGraphPhysicalSource
                .AcquireAsync(
                    Frame,
                    principal.Metadata,
                    values,
                    cancellationToken)
                .ConfigureAwait(false);

            using var cursor = range.OpenCursor(Required(principal));
            using var found = await cursor
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (found is null)
            {
                return null;
            }

            if (found.Count != 1)
            {
                throw Invariant("A declared physical principal key returned several actual principals.");
            }

            return MySqlGraphProjection.Compose(principal.Key!, Parts(principal.Key!, found, 0));
        }

        private async ValueTask<Dictionary<IProperty, object?>?> KeyValuesAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            object value,
            object? graph,
            CancellationToken cancellationToken
        )
        {
            var parts = Snapshot(key, value);

            if (!await MySqlGraphNativeLiteralEquality
                .MatchAsync(Frame, key, parts, cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            var values = new Dictionary<IProperty, object?>();

            // WHY: Known graph scopes use the installed child scope/owner prefix. Unknown
            // domain resolution instead uses the installed owner-first access path.
            await AddScopeAsync(source, graph, values, cancellationToken)
                .ConfigureAwait(false);

            await AddMappedAsync(key, parts, values, cancellationToken)
                .ConfigureAwait(false);

            return values;
        }

        private async ValueTask<Dictionary<IProperty, object?>?> AlternativeAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor key,
            object value,
            object? graph,
            CancellationToken cancellationToken
        )
        {
            if (!key.CanonicalType.IsGenericType
                || key.CanonicalType.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>))
            {
                return null;
            }

            var simple = MySqlGraphCanonicalIdentity.ReadSimpleKey(value);

            if (simple.Kind is not EdgeKind.Undirected)
            {
                return null;
            }

            var reverse = MySqlGraphCanonicalIdentity.CreateSimpleKey(
                key.CanonicalType,
                simple.Second,
                simple.First,
                simple.Kind);

            return await KeyValuesAsync(source, key, reverse, graph, cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask<Dictionary<IProperty, object?>> ScopeAsync(
            GraphSourceDescriptor source,
            object graph,
            CancellationToken cancellationToken
        )
        {
            var values = new Dictionary<IProperty, object?>();
            await AddScopeAsync(source, graph, values, cancellationToken)
                .ConfigureAwait(false);

            return values;
        }

        private async ValueTask AddScopeAsync(
            GraphSourceDescriptor source,
            object? graph,
            Dictionary<IProperty, object?> values,
            CancellationToken cancellationToken
        )
        {
            if (source.GraphKey is not { } scope
                || graph is null)
            {
                return;
            }

            if (FindScope(source) is { } captured)
            {
                var table = new MySqlGraphMutationTable(
                    source.Metadata,
                    Binding.Context.GetService<ISqlGenerationHelper>());

                foreach (var (property, value) in captured.BindValues(Frame, table))
                {
                    await AddAsync(values, property, value, cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }

            var parts = Snapshot(scope, graph);

            if (!await MySqlGraphNativeLiteralEquality
                .MatchAsync(Frame, scope, parts, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The native scope differs from this source's complete literal family.");
            }

            for (var index = 0; index < scope.Components.Count; index++)
            {
                if (scope.Components[index].Property is { } property)
                {
                    await AddAsync(values, property.Metadata, parts[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private async ValueTask AddAsync(
            Dictionary<IProperty, object?> values,
            IProperty property,
            object? value,
            CancellationToken cancellationToken
        )
        {
            if (values.TryGetValue(property, out var previous))
            {
                var collation = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name && fact.PropertyName == property.Name)
                    ?.Collation;

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        property.GetRelationalTypeMapping(),
                        collation,
                        previous,
                        value,
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("One physical scope/owner property received incompatible native coordinates.");
                }

                return;
            }

            values.Add(property, MySqlGraphNativeParameter.SnapshotMappedValue(property, value));
        }

        private async ValueTask AddMappedAsync(
            GraphKeyDescriptor key,
            object?[] parts,
            Dictionary<IProperty, object?> values,
            CancellationToken cancellationToken
        )
        {
            for (var index = 0; index < key.Components.Count; index++)
            {
                if (key.Components[index].Property is { } property)
                {
                    await AddAsync(values, property.Metadata, parts[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private void AddRoot(
            MySqlGraphPhysicalSource.Range range
        )
        {
            try
            {
                _roots.Add(range);
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(range, null);
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(Frame.Boundary, primary, cleanup));

                throw;
            }
        }

        private async ValueTask AddDomainAsync(
            GraphKeyDescriptor key,
            object?[] parts,
            CancellationToken cancellationToken
        )
        {
            // WHY: Native collations can equate different CLR values. The bounded retained
            // domain set must use that same native equality and ordering instead of CLR hashing.
            var ordering = _domainKey ??= key;
            var ordered = new object?[ordering.Components.Count];

            for (var index = 0; index < ordered.Length; index++)
            {
                var component = MySqlGraphCanonicalIdentity.Component(key, ordering.Components[index].Path);
                ordered[index] = parts[component.Index];
            }

            var low = 0;
            var high = _domains.Count;

            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var comparison = await MySqlGraphNativeLiteralEquality
                    .CompareKeysAsync(
                        Frame,
                        ordering,
                        ordered,
                        _domains[middle].Parts,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (comparison == 0)
                {
                    return;
                }

                if (comparison < 0)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            Frame.Execution.Retain(1);

            try
            {
                _domains.Insert(low, new Domain(MySqlGraphProjection.Compose(ordering, ordered), ordered));
            }
            catch
            {
                Frame.Execution.Release(1);

                throw;
            }
        }

        private ValueTask AddFixedDomainAsync(
            object value,
            CancellationToken operationCancellationToken
        )
        {
            Frame.Execution.Checkpoint(operationCancellationToken);

            if (_domains.Count == 0)
            {
                Frame.Execution.Retain(1);

                try
                {
                    _domains.Add(new Domain(value, []));
                }
                catch
                {
                    Frame.Execution.Release(1);

                    throw;
                }
            }

            return ValueTask.CompletedTask;
        }

        private GraphSourceDescriptor Declared(
            string path
        ) => Binding.Descriptor.Sources.Single(source =>
            StringComparer.Ordinal.Equals(source.Path, path));

        private static IProperty[] Required(
            GraphSourceDescriptor source
        ) => MySqlGraphWriteProtection
            .MaintenanceScope
            .RequiredProperties(source)
            .Concat(
                source.Kind is GraphSourceKind.Recurrence
                    ? source
                        .Roles
                        .Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey)
                        .Properties
                        .Select(property => property.Metadata)
                    : [])
            .Concat(
                GraphSourceScope.IsAuxiliary(source.Kind)
                    ? GraphSourceScope
                        .OwnerRole(source)
                        .Properties
                        .Select(property => property.Metadata)
                    : [])
            .Distinct()
            .ToArray();

        private static IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> Comparisons(
            GraphSourceDescriptor source
        ) => source.EdgeKind is { } kind
            ?
            [
                new MySqlGraphNativeProtectionRead.Comparison(
                    kind.Metadata,
                    kind.Metadata,
                    MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Directed)
                        .Value),
                new MySqlGraphNativeProtectionRead.Comparison(
                    kind.Metadata,
                    kind.Metadata,
                    MySqlGraphOriginalIdentity.KindConstant(source, EdgeKind.Undirected)
                        .Value),
            ]
            : [];

        internal Exception? Release(
            Exception? failure
        )
        {
            if (IsDisposed)
            {
                return failure;
            }

            IsDisposed = true;

            for (var index = _roots.Count - 1; index >= 0; index--)
            {
                var cleanup = GraphReadCleanup.Capture(_roots[index], null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }

            failure = MySqlGraphMutationCleanup.Release(
                Frame.Boundary,
                Frame.Execution,
                1L + _selected.Count + _domains.Count,
                failure);

            _roots.Clear();
            _selected.Clear();
            _children.Clear();
            _domains.Clear();

            return failure;
        }
    }

    private sealed record Domain(
        object Value,
        object?[] Parts
    );
}
