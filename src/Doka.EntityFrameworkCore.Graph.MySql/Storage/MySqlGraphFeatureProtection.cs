namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns physical auxiliary closure independently of logical and ordinary B membership.</summary>
internal static partial class MySqlGraphFeatureProtection
{
    /// <summary>Acquires every actual physical owner and child range before publishing this closure.</summary>
    internal static ValueTask<Protection> AcquireAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphOperand,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        CancellationToken cancellationToken
    ) => Protection.CreateAsync(frame, binding, graphOperand, requiredSources, cancellationToken);

    /// <summary>Creates a selected-source capability whose ranges are acquired only for actual owner inputs.</summary>
    internal static Protection Bounded(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphOperand
    ) => Protection.CreateBounded(frame, binding, graphOperand);

    /// <summary>Resolves all native domains of one frozen auxiliary owner input, including real absence.</summary>
    internal static ValueTask<DomainResolution> ResolveDomainsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphSourceKey typedOwnerModel,
        CancellationToken cancellationToken
    ) => DomainResolution.ResolveAsync(frame, binding, source, typedOwnerModel, cancellationToken);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] ReadParts(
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

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object?[] Snapshot(
        GraphKeyDescriptor key,
        GraphKeyValue value
    )
    {
        var parts = value.Split(key);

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
        private readonly GraphInstanceKey _graphOperand;
        private readonly Builder _owner;

        private Protection(
            Builder owner,
            GraphInstanceKey graphOperand
        )
        {
            _owner = owner;
            _graphOperand = graphOperand;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Sources = Array.AsReadOnly(owner.Selected.ToArray());
        }

        internal bool IsBounded => _owner.IsBounded;

        /// <summary>Gets the immutable metadata closure; this exposes no rows or membership bits.</summary>
        private IReadOnlyList<GraphSourceDescriptor> Sources { get; }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        internal static async ValueTask<Protection> CreateAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphOperand,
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

        internal static Protection CreateBounded(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphOperand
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
            GraphSourceKey owner,
            CancellationToken cancellationToken
        ) => _owner.AcquireOwnerRangeAsync(source, owner, _graphOperand, cancellationToken);

        internal ValueTask<IReadOnlyList<MySqlGraphNativeProtectionRead.Prefix>> AcquireParentRangesAsync(
            GraphSourceDescriptor child,
            GraphSourceKey owner,
            CancellationToken cancellationToken
        ) => _owner.AcquireParentRangesAsync(child, owner, _graphOperand, cancellationToken);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal ValueTask<GraphSourceKey> PotentialSimpleOwnerAsync(
            GraphSourceDescriptor source,
            Type keyType,
            Func<IProperty, object?> value,
            CancellationToken cancellationToken
        ) => _owner.PotentialSimpleOwnerAsync(source, keyType, value, _graphOperand, cancellationToken);

        /// <summary>Requires the actual prepared source and unchanged native owner, never a matching Boolean.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand
        )
        {
            _owner.RequireCurrent(frame, binding);

            if (!ReferenceEquals(graphOperand, _graphOperand)
                || Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw Invariant("The physical source does not belong to this actual prepared graph closure.");
            }
        }

        /// <summary>Borrows an opened range locator; an absent child range grants no table proof.</summary>
        internal MySqlGraphNativeLocator? TryRequireLocator(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand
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
            GraphInstanceKey graphOperand
        )
        {
            RequireCurrent(frame, binding, source, graphOperand);

            return _owner.FindScope(source);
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
                    .Select(domain => GraphInstanceKey.FromTracked(Binding.Descriptor.GraphKeyType, domain.Value))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }

        /// <summary>Gets the actual definition whose native identity resolved these domains.</summary>
        internal GraphBinding Binding { get; }

        /// <summary>Gets the exact auxiliary source owning the frozen input.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets complete native-distinct canonical graph operands from the protected lookup.</summary>
        internal IReadOnlyList<GraphInstanceKey> Domains { get; }

        public void Dispose() => GraphReadCleanup.Throw(_owner.Release(null));

        /// <summary>Freezes the real mapped input before acquiring native parent and child closure.</summary>
        internal static async ValueTask<DomainResolution> ResolveAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphSourceKey typedOwnerModel,
            CancellationToken cancellationToken
        )
        {
            RequireBinding(frame, binding);
            _ = GraphSourceScope.Resolve(binding.Descriptor, source);
            var role = GraphSourceScope.OwnerRole(source);
            var key = role.KeyBinding ?? throw Invariant("An auxiliary source has no complete owner input.");
            var frozen = GraphSourceKey.FromTracked(
                key.CanonicalType,
                MySqlGraphProjection.Compose(key, Snapshot(key, typedOwnerModel)));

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

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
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

    private sealed partial class Builder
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

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        internal async ValueTask<MySqlGraphNativeProtectionRead.Prefix> AcquireOwnerRangeAsync(
            GraphSourceDescriptor source,
            GraphSourceKey owner,
            GraphInstanceKey graph,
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

        internal async ValueTask<IReadOnlyList<MySqlGraphNativeProtectionRead.Prefix>> AcquireParentRangesAsync(
            GraphSourceDescriptor child,
            GraphSourceKey owner,
            GraphInstanceKey graph,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(Frame, Binding);
            var parent = Declared(child.OwnerPath ?? throw Invariant("An affected feature has no parent."));
            List<MySqlGraphNativeProtectionRead.Prefix> prefixes = [];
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
            GraphInstanceKey graph,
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

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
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
            GraphInstanceKey graph,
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
            GraphSourceKey owner,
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

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record Domain(
        object Value,
        object?[] Parts
    );
}
