namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    /// <summary>Captures finite original witnesses before EF can change identities or source participation.</summary>
    internal Task PrepareAsync(
        CancellationToken cancellationToken
    ) => _transition.PrepareAsync(this, cancellationToken);

    private async Task RegisterDatabaseImageColumnsAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to register selected Host columns in their captured order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var store = _views[index].Store;
            var captured = GraphRelationalMutationPhysicalSources.All(store.Binding.Descriptor);
            var seen = new HashSet<IEntityType>(ReferenceEqualityComparer.Instance);
            long reserved = 0;

            try
            {
                // WHY: Keep ordered index access to register selected Host columns in their captured order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var selected = 0; selected < _plan.Entries.Count; selected++)
                {
                    var entry = _plan.Entries[selected];

                    if (captured.All(source => !ReferenceEquals(source.Metadata, entry.EntityType))
                        || seen.Contains(entry.EntityType))
                    {
                        continue;
                    }

                    _plan.Execution.Retain(1);
                    reserved++;
                    seen.Add(entry.EntityType);
                    await store
                        .RegisterDatabaseImageColumnsAsync(entry.EntityType, entry.Properties, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                _plan.Execution.Release(reserved);
            }
        }
    }

    /// <summary>Verifies final native images and updates their shared proof/derived-state owners once.</summary>
    internal async Task FinishAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        _attempt = attempt;

        try
        {
            await _transition
                .CompleteAsync(this, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _attempt = null;
        }
    }

    private async Task FinishSourcesAsync(
        Effect effect,
        GraphHostAdjacencyPublicationPhase order,
        CancellationToken cancellationToken
    )
    {
        var store = effect.View.Store;

        // WHY: Keep ordered index access to finish sources in the retained order for this publication phase.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < effect.Sources.Count; index++)
        {
            var source = effect.Sources[index];
            var priority = GraphHostAdjacencyTransition.Publication(source.Source.Kind, source.After is null);

            if (priority != order)
            {
                continue;
            }

            if (source.Source.Kind is GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge
                or GraphSourceKind.Instance)
            {
                if (source is { NodeAddressWithdrawn: true, After: { } newAddress })
                {
                    // WHY: A surviving Host row can expose a different canonical key without
                    // becoming an EF Added entry. Its new compact principal must exist before
                    // any original publishes references to that address.
                    await GraphRelationalAdjacencyState
                        .PublishPreparedNodeAsync(store, newAddress, cancellationToken)
                        .ConfigureAwait(false);
                }

                if ((effect.Changed && (source.Before is not null || source.After is not null))
                    || source.Before is null != source.After is null
                    || (source is { Before: { } before, After: { } after }
                        && await GraphRelationalMutationRows
                            .HasChangedAsync(store, before, after, cancellationToken)
                            .ConfigureAwait(false)))
                {
                    await store
                        .FinishDerivedStateAsync(source.Before, source.After, cancellationToken)
                        .ConfigureAwait(false);

                    effect.View.Changed = true;

                    if (_executor.CapturesHostDirect
                        && source.Source.Kind is GraphSourceKind.Edge)
                    {
                        await GraphRelationalHostEdgeEffects
                            .For(store.Binding.Descriptor)
                            .PublishAsync(
                                _executor,
                                store,
                                source.BeforeReference,
                                source.Before,
                                source.After,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                if (source is { AdjacencyWithdrawn: true, After: { } published })
                {
                    await GraphRelationalAdjacencyState
                        .PublishPreparedOriginalAsync(store, published, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            else if (GraphSourceScope.IsAuxiliary(source.Source.Kind))
            {
                if (effect.Changed)
                {
                    await MarkAuxiliaryParentsAsync(effect, source, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private IEnumerable<GraphHostAdjacencyBinding> SourceBindings(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphModelDescriptor definition
    )
    {
        var seen = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);

        // WHY: Keep ordered index access to yield the existing binding order while rejecting duplicate sources.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entry.AdjacencyBindings.Count; index++)
        {
            var binding = entry.AdjacencyBindings[index];

            if (ReferenceEquals(binding.Definition, definition)
                && seen.Add(binding.Source))
            {
                yield return binding;
            }
        }

        var domains = Domains(entry);

        // WHY: Keep ordered index access to yield the existing binding order while rejecting duplicate sources.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < domains.Count; index++)
        {
            var domain = domains[index];

            if (ReferenceEquals(domain.Entry, entry)
                && ReferenceEquals(domain.Binding.Definition, definition)
                && domain.Binding.Source is { } source
                && seen.Add(source))
            {
                yield return new GraphHostAdjacencyBinding(definition, source, domain.Binding.Properties);
            }
        }
    }

    private bool RequiresBroadPreparation(
        Effect effect
    )
    {
        if (HasDependencyDomain(effect))
        {
            return true;
        }

        // WHY: Keep ordered index access to stop at the first source requiring broad preparation.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < effect.Sources.Count; index++)
        {
            var selected = effect.Sources[index];
            if (GraphHostAdjacencyTransition.Impact(
                        effect.Entry,
                        new GraphHostAdjacencyBinding(
                            effect.View.Store.Binding.Descriptor,
                            selected.Source,
                            selected.Aliases))
                    is GraphHostAdjacencyImpact.Instance
                && effect.Entry.State is not EntityState.Added)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasDependencyDomain(
        Effect effect
    )
    {
        var domains = Domains(effect.Entry);

        // WHY: Keep ordered index access to stop at the first matching dependency domain.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < domains.Count; index++)
        {
            var domain = domains[index];

            if (ReferenceEquals(domain.Binding.Definition, effect.View.Store.Binding.Descriptor)
                && domain.Binding.Source is null)
            {
                return true;
            }
        }

        return false;
    }

    private bool ContainsStore(
        GraphRelationalMutationStore store
    )
    {
        // WHY: Keep ordered index access to find the first retained view with this store identity.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _views.Count; index++)
        {
            if (ReferenceEquals(_views[index].Store, store))
            {
                return true;
            }
        }

        return false;
    }

    private IReadOnlyList<GraphHostMutationPlan.DomainSnapshot> Domains(
        GraphHostMutationPlan.EntrySnapshot entry
    ) => _domains.TryGetValue(entry, out var domains)
        ? domains
        : Array.Empty<GraphHostMutationPlan.DomainSnapshot>();
}
