namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphFeatureProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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

        internal async Task ProtectAsync(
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

        private async Task ChildrenAsync(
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

        internal async Task ProtectInputAsync(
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
}
