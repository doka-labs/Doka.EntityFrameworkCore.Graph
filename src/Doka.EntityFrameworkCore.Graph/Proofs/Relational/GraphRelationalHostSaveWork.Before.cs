namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    async ValueTask IGraphHostAdjacencyPreparation.CaptureBeforeAsync(
        CancellationToken cancellationToken
    )
    {
        IndexDomains();

        // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _targets.Targets.Count; index++)
        {
            var target = _targets.Targets[index];
            var store = await _root
                .ForBindingAsync(target.Binding, target.GraphKey, cancellationToken)
                .ConfigureAwait(false);

            if (ContainsStore(store))
            {
                continue;
            }

            Reserve(1);
            var view = new View(store);
            _views.Add(view);
        }

        await RegisterDatabaseImageColumnsAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Classify the complete frozen write set before any proof or adjacency write.
        // A nonlocal source needs a native old relation; a local point journal must not copy
        // the whole graph merely because the operation uses coordinated Host persistence.
        // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];
            var store = view.Store;

            // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
            {
                var entry = _plan.Entries[entryIndex];
                var memberships = _targets.ForEntry(entry);
                var selected = false;

                // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var member = 0; member < memberships.Count; member++)
                {
                    var address = memberships[member];

                    if (ReferenceEquals(address.Binding.Descriptor, store.Binding.Descriptor)
                        && ReferenceEquals(
                            await _root
                                .ForBindingAsync(address.Binding, address.GraphKey, cancellationToken)
                                .ConfigureAwait(false),
                            store))
                    {
                        selected = true;

                        break;
                    }
                }

                if (!selected)
                {
                    continue;
                }

                AddEffect(view, entry);
            }
        }

        var requiresDatabaseImages = false;

        // WHY: Inspect every retained view by index; one broad view must not skip later bootstrap checks.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];
            requiresDatabaseImages |= view.Broad
                || await GraphRelationalAdjacencyState
                    .RequiresBootstrapAsync(view.Store, cancellationToken)
                    .ConfigureAwait(false);
        }

        if (requiresDatabaseImages)
        {
            // WHY: First coverage may be published only after a newly inserted instance exists.
            // Reserve its complete rollback reference before any private proof or Host effect;
            // established local scopes continue to use only addressed point images.
            await _root
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];
            var store = view.Store;
            await GraphRelationalVersions
                .PrepareInstanceAsync(store, cancellationToken)
                .ConfigureAwait(false);

            using (var instance = await GraphRelationalVersions
                .InstanceAsync(store, cancellationToken)
                .ConfigureAwait(false))
            {
                view.ExistingInstance = instance is not null
                    || store.Binding.Descriptor.Sources
                        .All(source => source.Kind is not GraphSourceKind.Instance);
            }

            await ReadBeforeSetsAsync(view, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var effectIndex = 0; effectIndex < _effects.Count; effectIndex++)
            {
                if (ReferenceEquals(_effects[effectIndex].View, view))
                {
                    await CaptureBeforeAsync(_effects[effectIndex], cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (view.Nonlocal)
            {
                await CaptureNonlocalSourcesAsync(view, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!view.Broad)
            {
                await CaptureIncidentSourcesAsync(view, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (view is { Broad: true, ExistingInstance: true })
            {
                await GraphRelationalAdjacencyState
                    .PrepareDefinitionAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (view.ExistingInstance)
            {
                // WHY: Publication metadata is bounded by retained generations. Population
                // validation belongs to maintenance or the explicitly nonlocal impact above.
                await GraphRelationalAdjacencyState
                    .PrepareInsertAsync(store, cancellationToken)
                    .ConfigureAwait(false);

                await PrepareAffectedSourcesAsync(view, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    async ValueTask IGraphHostAdjacencyPreparation.WithdrawBeforeAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to withdraw selected sources in their retained order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];
            var store = view.Store;

            // WHY: A declared dependency or principal/key movement can affect rows absent from
            // the tracked write list. Suspend only that protected definition's derived closure.
            if (view is { Broad: true, ExistingInstance: true })
            {
                view.Suspension = await GraphRelationalAdjacencyState
                    .SuspendPreparedDefinitionAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!view.Broad)
            {
                await WithdrawIncidentSourcesAsync(view, cancellationToken)
                    .ConfigureAwait(false);

                // WHY: Keep ordered index access to withdraw selected sources in their retained order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var effectIndex = 0; effectIndex < _effects.Count; effectIndex++)
                {
                    var effect = _effects[effectIndex];

                    if (!ReferenceEquals(effect.View, view))
                    {
                        continue;
                    }

                    // WHY: Keep ordered index access to withdraw selected sources in their retained order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
                    {
                        var source = effect.Sources[sourceIndex];

                        if (source.Before is not { } before
                            || source.AdjacencyWithdrawn)
                        {
                            continue;
                        }

                        var node = before.Source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode;
                        var movesNode = node
                            && GraphHostAdjacencyTransition.MovesNodeIdentity(
                                effect.Entry,
                                new GraphHostAdjacencyBinding(store.Binding.Descriptor, source.Source, source.Aliases));

                        if (before.Source.Kind is GraphSourceKind.Edge
                            || effect.Entry.State is EntityState.Deleted
                            || movesNode)
                        {
                            await GraphRelationalAdjacencyState
                                .WithdrawPreparedAsync(store, before, cancellationToken)
                                .ConfigureAwait(false);

                            source.AdjacencyWithdrawn = !node;
                            source.NodeAddressWithdrawn = node;
                        }
                    }
                }
            }
        }
    }

    private void IndexDomains()
    {
        // WHY: Domains are already frozen. Index their actual entry identities once, instead of
        // scanning the complete Host batch for every entry and producing quadratic preparation work.
        // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _plan.Domains.Count; index++)
        {
            var domain = _plan.Domains[index];

            if (!_domains.TryGetValue(domain.Entry, out var domains))
            {
                Reserve(1);
                domains = [];
                _domains.Add(domain.Entry, domains);
            }

            Reserve(1);
            domains.Add(domain);
        }
    }

    private void AddEffect(
        View view,
        GraphHostMutationPlan.EntrySnapshot entry
    )
    {
        Reserve(1);
        var effect = new Effect(view, entry);
        _effects.Add(effect);

        foreach (var binding in SourceBindings(entry, view.Store.Binding.Descriptor))
        {
            Reserve(1);
            effect.Sources.Add(new SourceEffect(binding.Source, binding.Properties));
        }

        view.Broad |= RequiresBroadPreparation(effect);
        view.Nonlocal |= HasDependencyDomain(effect);
    }

    private async Task CaptureBeforeAsync(
        Effect effect,
        CancellationToken cancellationToken
    )
    {
        var entry = effect.Entry;
        var store = effect.View.Store;

        if (!effect.BeforeRead
            && (entry.State is not EntityState.Added || !UnknownLocator(entry)))
        {
            effect.Before = await store
                .ReadPhysicalRowAsync(
                    entry.EntityType,
                    Locator(entry, original: entry.State is not EntityState.Added, null),
                    cancellationToken,
                    entry.Properties)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to prepare retained owners and sources in capture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < effect.Sources.Count; index++)
        {
            var source = effect.Sources[index];

            if (entry.State is EntityState.Added)
            {
                if (GraphSourceScope.IsAuxiliary(source.Source.Kind))
                {
                    await CaptureAuxiliaryParentAsync(effect, source, original: false, cancellationToken)
                        .ConfigureAwait(false);
                }

                continue;
            }

            if (!source.BeforeRead)
            {
                source.Before = await LogicalAsync(
                        store,
                        source.Source,
                        SourceLocator(
                            entry,
                            source.Source,
                            source.Aliases,
                            original: true,
                            null),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (source.Before is { } before)
            {
                await GraphRelationalMutationRows
                    .CaptureKeysAsync(store, before, cancellationToken)
                    .ConfigureAwait(false);

                if (_executor.CapturesHostDirect
                    && before.Source.Kind is GraphSourceKind.Edge)
                {
                    Reserve(1);
                    source.BeforeReference = await GraphRelationalHostEdgeEffects
                        .For(store.Binding.Descriptor)
                        .CaptureAsync(store, before, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (entry.State is EntityState.Deleted)
                {
                    await GraphRelationalVersions
                        .PrepareDeleteAsync(store, before, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (GraphSourceScope.IsAuxiliary(source.Source.Kind))
            {
                await CaptureAuxiliaryParentAsync(effect, source, original: true, cancellationToken)
                    .ConfigureAwait(false);

                if (entry.State is EntityState.Modified)
                {
                    await CaptureAuxiliaryParentAsync(effect, source, original: false, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }
}
