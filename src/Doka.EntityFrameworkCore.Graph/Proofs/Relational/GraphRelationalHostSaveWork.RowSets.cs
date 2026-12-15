namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    /// <summary>
    /// Reads the physical and logical before-images of one view's effects as row sets, so a large Host save costs
    /// one native read per chunk instead of one per entry; each effect then consumes its own result.
    /// </summary>
    private async Task ReadBeforeSetsAsync(
        View view,
        CancellationToken cancellationToken
    )
    {
        var physical = new Dictionary<(IEntityType Type, PropertySet Properties), List<Effect>>();
        var logical = new Dictionary<GraphSourceDescriptor, List<SourceEffect>>(ReferenceEqualityComparer.Instance);
        var owners = new Dictionary<SourceEffect, Effect>(ReferenceEqualityComparer.Instance);

        // WHY: Keep ordered index access so every set keeps the capture order of its effects.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var entry = effect.Entry;

            if (!ReferenceEquals(effect.View, view)
                || (entry.State is EntityState.Added && UnknownLocator(entry)))
            {
                continue;
            }

            Add(physical, (entry.EntityType, new PropertySet(entry.Properties)), effect);

            if (entry.State is EntityState.Added)
            {
                continue;
            }

            // WHY: Keep ordered index access so every set keeps the capture order of its effects.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];
                Add(logical, source.Source, source);
                owners.Add(source, effect);
            }
        }

        foreach (var ((type, properties), effects) in physical)
        {
            var rows = await view
                .Store
                .ReadPhysicalRowsAsync(
                    type,
                    effects
                        .Select(effect => (IReadOnlyDictionary<IProperty, object?>)Locator(
                            effect.Entry,
                            original: effect.Entry.State is not EntityState.Added,
                            null))
                        .ToArray(),
                    cancellationToken,
                    properties.Properties)
                .ConfigureAwait(false);

            for (var index = 0; index < effects.Count; index++)
            {
                effects[index].Before = rows[index];
                effects[index].BeforeRead = true;
            }
        }

        foreach (var (descriptor, sources) in logical)
        {
            var rows = await view
                .Store
                .ReadLogicalRowsAsync(
                    descriptor,
                    sources
                        .Select(source => (IReadOnlyDictionary<IProperty, object?>)SourceLocator(
                            owners[source].Entry,
                            source.Source,
                            source.Aliases,
                            original: true,
                            null))
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (rows is null)
            {
                continue;
            }

            for (var index = 0; index < sources.Count; index++)
            {
                sources[index].Before = rows[index];
                sources[index].BeforeRead = true;
            }
        }
    }

    /// <summary>
    /// Reads the physical and logical after-images of every effect as row sets and proves the absence of every
    /// deleted owner; each effect then consumes its own result.
    /// </summary>
    private async Task ReadAfterSetsAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        var physical =
            new Dictionary<(GraphRelationalMutationStore Store, IEntityType Type, PropertySet Properties),
                List<Effect>>();

        var deleted =
            new Dictionary<(GraphRelationalMutationStore Store, IEntityType Type, PropertySet Properties),
                List<Effect>>();

        var logical =
            new Dictionary<(GraphRelationalMutationStore Store, GraphSourceDescriptor Source), List<SourceEffect>>();

        var owners = new Dictionary<SourceEffect, Effect>(ReferenceEqualityComparer.Instance);
        GroupAfterSets(physical, deleted, logical, owners);

        foreach (var ((store, type, properties), effects) in deleted)
        {
            var remaining = await store
                .ReadPhysicalRowsAsync(
                    type,
                    effects
                        .Select(effect => (IReadOnlyDictionary<IProperty, object?>)Locator(
                            effect.Entry,
                            original: true,
                            null))
                        .ToArray(),
                    cancellationToken,
                    properties.Properties)
                .ConfigureAwait(false);

            if (ReleaseRemaining(remaining))
            {
                throw Invalid("The selected Host deletion left its actual physical owner present.");
            }
        }

        foreach (var ((store, type, properties), effects) in physical)
        {
            var rows = await store
                .ReadPhysicalRowsAsync(
                    type,
                    effects
                        .Select(effect => (IReadOnlyDictionary<IProperty, object?>)Locator(
                            effect.Entry,
                            original: false,
                            attempt))
                        .ToArray(),
                    cancellationToken,
                    properties.Properties)
                .ConfigureAwait(false);

            // WHY: Every surviving effect receives its after-image here; the capture loop only consumes it.
            for (var index = 0; index < effects.Count; index++)
            {
                effects[index].After = rows[index];
            }
        }

        foreach (var ((store, descriptor), sources) in logical)
        {
            var rows = await store
                .ReadLogicalRowsAsync(
                    descriptor,
                    sources
                        .Select(source => (IReadOnlyDictionary<IProperty, object?>)SourceLocator(
                            owners[source].Entry,
                            source.Source,
                            source.Aliases,
                            original: false,
                            attempt))
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (rows is null)
            {
                continue;
            }

            for (var index = 0; index < sources.Count; index++)
            {
                sources[index].After = rows[index];
                sources[index].AfterRead = true;
            }
        }
    }

    /// <summary>Groups the effects into deleted owners, physical after-images and logical after-images.</summary>
    private void GroupAfterSets(
        Dictionary<(GraphRelationalMutationStore Store, IEntityType Type, PropertySet Properties), List<Effect>>
            physical,
        Dictionary<(GraphRelationalMutationStore Store, IEntityType Type, PropertySet Properties), List<Effect>>
            deleted,
        Dictionary<(GraphRelationalMutationStore Store, GraphSourceDescriptor Source), List<SourceEffect>> logical,
        Dictionary<SourceEffect, Effect> owners
    )
    {
        // WHY: Keep ordered index access so every set keeps the capture order of its effects.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var entry = effect.Entry;
            var store = effect.View.Store;

            if (entry.State is EntityState.Deleted)
            {
                Add(deleted, (store, entry.EntityType, new PropertySet(entry.Properties)), effect);

                continue;
            }

            Add(physical, (store, entry.EntityType, new PropertySet(entry.Properties)), effect);

            // WHY: Keep ordered index access so every set keeps the capture order of its effects.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];
                Add(logical, (store, source.Source), source);
                owners.Add(source, effect);
            }
        }
    }

    /// <summary>Releases the rows still found for deleted owners.</summary>
    /// <returns><see langword="true" /> when at least one deleted owner is still present.</returns>
    private bool ReleaseRemaining(
        GraphRelationalMutationRow?[] remaining
    )
    {
        var present = false;

        // WHY: Keep ordered index access to release every remaining row before the rejection.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < remaining.Length; index++)
        {
            present |= remaining[index] is not null;
            Release(remaining[index]);
        }

        return present;
    }

    // WHY: The sets only group effects that the work already retains for one read and end with it, so they
    // reserve no execution budget of their own.
    private static void Add<TKey, TValue>(
        Dictionary<TKey, List<TValue>> sets,
        TKey key,
        TValue value
    )
        where TKey : notnull
    {
        if (!sets.TryGetValue(key, out var set))
        {
            set = [];
            sets.Add(key, set);
        }

        set.Add(value);
    }

    /// <summary>Groups snapshots with the same property references in the same order.</summary>
    private readonly struct PropertySet : IEquatable<PropertySet>
    {
        public PropertySet(
            IReadOnlyList<IProperty> properties
        )
        {
            Properties = properties;
        }

        internal IReadOnlyList<IProperty> Properties { get; }

        public bool Equals(
            PropertySet other
        )
        {
            if (Properties.Count != other.Properties.Count)
            {
                return false;
            }

            // WHY: Keep ordered index access to compare the snapshot properties in their order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < Properties.Count; index++)
            {
                if (!ReferenceEquals(Properties[index], other.Properties[index]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(
            object? obj
        ) => obj is PropertySet other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();

            // WHY: Keep ordered index access to hash the snapshot properties in their order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Properties.Count; index++)
            {
                hash.Add(RuntimeHelpers.GetHashCode(Properties[index]));
            }

            return hash.ToHashCode();
        }
    }
}
