namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains finite live-index domains across one genuine Host save on either native writer.</summary>
internal sealed class GraphNodeIndexHostSave : IDisposable
{
    private readonly Func<GraphModelDescriptor, GraphBinding> _bind;
    private readonly List<GraphNodeIndexChange> _changes = [];
    private readonly Dictionary<GraphModelDescriptor, IEqualityComparer<GraphInstanceKey>> _comparers = [];

    private readonly Dictionary<GraphNodeIndexDescriptor, Dictionary<GraphInstanceKey, Publication>> _domains =
        new(ReferenceEqualityComparer.Instance);

    private readonly Func<GraphNodeIndexChange, GraphHostProofSaveAttempt?, CancellationToken,
        ValueTask<IReadOnlyList<GraphInstanceKey>>> _inheritedDomains;

    private readonly GraphHostMutationPlan _plan;
    private readonly List<Publication> _publications = [];
    private long _retained;

    private GraphNodeIndexHostSave(
        GraphHostMutationPlan plan,
        Func<GraphModelDescriptor, GraphBinding> bind,
        Func<GraphNodeIndexChange, GraphHostProofSaveAttempt?, CancellationToken,
            ValueTask<IReadOnlyList<GraphInstanceKey>>> inheritedDomains
    )
    {
        _plan = plan;
        _bind = bind;
        _inheritedDomains = inheritedDomains;
    }

    /// <summary>Gets whether actual written inputs selected any live maintenance work.</summary>
    internal bool HasChanges => _changes.Count != 0;

    public void Dispose()
    {
        _changes.Clear();
        _publications.Clear();
        _comparers.Clear();
        _domains.Clear();
        _plan.Execution.Release(_retained, GraphRetainedRole.Scratch);
        _retained = 0;
    }

    /// <summary>Leaves unconfigured and fixed-only saves on their original allocation-free path.</summary>
    internal static GraphNodeIndexHostSave? Create(
        GraphHostMutationPlan plan,
        Func<GraphModelDescriptor, GraphBinding> bind,
        Func<GraphNodeIndexChange, GraphHostProofSaveAttempt?, CancellationToken,
            ValueTask<IReadOnlyList<GraphInstanceKey>>> inheritedDomains
    ) => plan.Index.Definitions.Any(GraphNodeIndexImpact.HasSynchronous)
        ? new GraphNodeIndexHostSave(plan, bind, inheritedDomains)
        : null;

    /// <summary>Captures original domains before the Host may change or delete their selected source rows.</summary>
    internal async ValueTask PrepareAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Stable indexed traversal avoids enumerator allocations across the retained Host batch.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: Bindings are already a captured ordered list; no projection or iterator is needed.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var binding = entry.AdjacencyBindings[bindingIndex];
                var changes = GraphNodeIndexImpact.Capture(entry, binding);

                // WHY: Retain each finite impact in its captured declaration order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var changeIndex = 0; changeIndex < changes.Count; changeIndex++)
                {
                    var change = changes[changeIndex];

                    Retain(1);
                    _changes.Add(change);
                    await CaptureDomainsAsync(change, null, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Publishes affected canonical domains once after persisted outputs and proofs are verified.</summary>
    internal async ValueTask CompleteAsync(
        GraphHostProofSaveAttempt attempt,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        // WHY: The captured list is stable across awaited reads; indexed access needs no iterator state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _changes.Count; index++)
        {
            await CaptureDomainsAsync(_changes[index], attempt, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Publish the already deduplicated finite domains in their original capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _publications.Count; index++)
        {
            var publication = _publications[index];
            _plan.Execution.Checkpoint(cancellationToken);

            if (publication.Ending)
            {
                await GraphNodeIndexMaintenance
                    .EndAsync(
                        publication.Binding,
                        publication.Index,
                        publication.GraphKey,
                        session,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await GraphNodeIndexMaintenance
                    .PublishAsync(
                        publication.Binding,
                        publication.Index,
                        publication.GraphKey,
                        session,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask CaptureDomainsAsync(
        GraphNodeIndexChange change,
        GraphHostProofSaveAttempt? attempt,
        CancellationToken cancellationToken
    )
    {
        _plan.Execution.Checkpoint(cancellationToken);
        var binding = _bind(change.Binding.Definition);
        var ending = change.Binding.Source.Kind is GraphSourceKind.Instance
            && change.Entry.State is EntityState.Deleted;

        var source = change.Binding.Source;
        var key = source.GraphKey
            ?? (source.Kind is GraphSourceKind.Instance
                ? source.Key
                : null);

        if (binding.Descriptor.FixedInstanceKey is { } fixedKey)
        {
            Add(binding, change.Index, fixedKey, ending);

            return;
        }

        if (key is null)
        {
            var domains = await _inheritedDomains(change, attempt, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Parent resolution already returned a finite native-qualified coordinate list.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < domains.Count; index++)
            {
                Add(binding, change.Index, domains[index], ending);
            }

            return;
        }

        if (attempt is null
            && change.Entry.State is not EntityState.Added)
        {
            Add(
                binding,
                change.Index,
                GraphInstanceKey.FromTracked(
                    binding.Descriptor.GraphKeyType,
                    GraphRelationalProjection.Compose(key, change.ReadDomain(original: true))),
                ending);
        }

        if (change.Entry.State is not EntityState.Deleted)
        {
            // WHY: Unknown generated domains are resolved only after the real pre-Accept output capture.
            // Their native before-save owner protection remains the coordinator's existing responsibility.
            var unknown = key.Properties.Any(property => change.Entry.IsUnknown(
                change.Binding.Properties[property.Metadata]));

            if (attempt is not null
                || !unknown)
            {
                Add(
                    binding,
                    change.Index,
                    GraphInstanceKey.FromTracked(
                        binding.Descriptor.GraphKeyType,
                        GraphRelationalProjection.Compose(key, change.ReadDomain(original: false, attempt))),
                    ending);
            }
        }
    }

    private void Add(
        GraphBinding binding,
        GraphNodeIndexDescriptor index,
        GraphInstanceKey graphKey,
        bool ending
    )
    {
        if (!_comparers.TryGetValue(binding.Descriptor, out var comparer))
        {
            var factory = typeof(GraphNodeIndexHostSave).GetMethod(
                    nameof(CreateComparer),
                    BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw GraphHostProofSavePlan.Invalid("The canonical index-domain comparer factory is absent.");

            comparer = factory
                .MakeGenericMethod(binding.Descriptor.GraphKeyType)
                .CreateDelegate<Func<GraphBinding, IEqualityComparer<GraphInstanceKey>>>()(binding);

            _comparers.Add(binding.Descriptor, comparer);
        }

        if (!_domains.TryGetValue(index, out var domains))
        {
            domains = new Dictionary<GraphInstanceKey, Publication>(comparer);
            _domains.Add(index, domains);
        }

        if (domains.TryGetValue(graphKey, out var existing))
        {
            existing.Ending |= ending;

            return;
        }

        Retain(2);
        var publication = new Publication(binding, index, graphKey) { Ending = ending };
        domains.Add(graphKey, publication);
        _publications.Add(publication);
    }

    private void Retain(
        long count
    )
    {
        _plan.Execution.Retain(count, GraphRetainedRole.Scratch);
        _retained += count;
    }

    [UsedImplicitly]
    private static DomainComparer<TKey> CreateComparer<TKey>(
        GraphBinding binding
    )
        where TKey : notnull
    {
        // WHY: Distinct CLR spellings can address one native graph domain; publication deduplication
        // needs the provider's complete equality/hash contract, not ordinary object equality.
        var comparer = binding.ReferenceProvider.GetGraphReferenceComparison<TKey>(binding.Descriptor)
                .QualifiedComparer
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Live index maintenance requires qualified complete graph-domain equality.");

        return new DomainComparer<TKey>(comparer);
    }

    private sealed class DomainComparer<TKey> : IEqualityComparer<GraphInstanceKey>
        where TKey : notnull
    {
        private readonly IEqualityComparer<TKey> _comparer;

        internal DomainComparer(
            IEqualityComparer<TKey> comparer
        )
        {
            _comparer = comparer;
        }

        public bool Equals(
            GraphInstanceKey? first,
            GraphInstanceKey? second
        ) => first is GraphInstanceKey<TKey> { Value: var left }
            && second is GraphInstanceKey<TKey> { Value: var right }
            && _comparer.Equals(left, right);

        public int GetHashCode(
            GraphInstanceKey value
        ) => _comparer.GetHashCode(value.Require<TKey>());
    }

    private sealed record Publication(
        GraphBinding Binding,
        GraphNodeIndexDescriptor Index,
        GraphInstanceKey GraphKey
    )
    {
        internal bool Ending { get; set; }
    }
}
