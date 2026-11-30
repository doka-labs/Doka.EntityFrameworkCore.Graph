namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns selected native before/after images until the original coordinated Host boundary completes.</summary>
internal sealed partial class GraphRelationalHostSaveWork : IAsyncDisposable, IGraphHostAdjacencyPreparation,
    IGraphHostAdjacencyPublication
{
    private readonly Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphHostMutationPlan.DomainSnapshot>>
        _domains;

    private readonly List<Effect> _effects;
    private readonly GraphRelationalMutationExecutor _executor;
    private readonly GraphHostMutationPlan _plan;
    private readonly GraphRelationalMutationStore _root;
    private readonly GraphRelationalHostSaveTargets _targets;

    private readonly GraphHostAdjacencyTransition _transition;
    private readonly List<View> _views;
    private GraphHostProofSaveAttempt? _attempt;
    private bool _disposed;
    private long _reserved;

    public GraphRelationalHostSaveWork(
        GraphHostMutationPlan plan,
        GraphRelationalHostSaveTargets targets,
        GraphRelationalMutationStore root,
        GraphRelationalMutationExecutor executor
    )
    {
        _plan = plan;
        _targets = targets;
        _root = root;
        _executor = executor;
        _transition = new GraphHostAdjacencyTransition();
        _views = [];
        _effects = [];
        _domains =
            new Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphHostMutationPlan.DomainSnapshot>>(
                ReferenceEqualityComparer.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        for (var index = _effects.Count - 1; index >= 0; index--)
        {
            var effect = _effects[index];
            Release(effect.Before);
            Release(effect.After);

            for (var selected = effect.Sources.Count - 1; selected >= 0; selected--)
            {
                Release(effect.Sources[selected].Before);
                Release(effect.Sources[selected].After);
            }
        }

        for (var index = _views.Count - 1; index >= 0; index--)
        {
            var parents = _views[index].AuxiliaryParents;

            for (var parent = parents.Count - 1; parent >= 0; parent--)
            {
                Release(parents[parent].Before);
            }

            Release(_views[index].Suspension);

            for (var incident = _views[index].IncidentOriginals.Count - 1; incident >= 0; incident--)
            {
                Release(
                    _views[index]
                        .IncidentOriginals[incident].Before);
            }

            for (var incident = _views[index].IncidentSets.Count - 1; incident >= 0; incident--)
            {
                var identities = _views[index]
                    .IncidentSets[incident];

                await ReleasePhysicalSetAsync(identities.After)
                    .ConfigureAwait(false);

                await ReleasePhysicalSetAsync(identities.Before)
                    .ConfigureAwait(false);
            }

            for (var tracked = _views[index].TrackedOriginals.Count - 1; tracked >= 0; tracked--)
            {
                var identities = _views[index]
                    .TrackedOriginals[tracked];

                await ReleasePhysicalSetAsync(identities.After)
                    .ConfigureAwait(false);

                await ReleasePhysicalSetAsync(identities.Before)
                    .ConfigureAwait(false);
            }

            var sources = _views[index].BeforeSources;

            for (var source = sources.Count - 1; source >= 0; source--)
            {
                try
                {
                    await sources[source]
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    _root.Boundary.RecordCleanup(cleanup);
                }
            }
        }

        _effects.Clear();
        _views.Clear();
        _domains.Clear();
        _plan.Execution.Release(_reserved);
        _reserved = 0;
    }

    async ValueTask IGraphHostAdjacencyPreparation.CaptureBeforeAsync(
        CancellationToken cancellationToken
    )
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

                Reserve(1);
                var effect = new Effect(view, entry);
                _effects.Add(effect);

                foreach (var binding in SourceBindings(entry, store.Binding.Descriptor))
                {
                    Reserve(1);
                    effect.Sources.Add(new SourceEffect(binding.Source, binding.Properties));
                }

                view.Broad |= RequiresBroadPreparation(effect);
                view.Nonlocal |= HasDependencyDomain(effect);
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

    async ValueTask IGraphHostAdjacencyPublication.CaptureAfterAsync(
        CancellationToken cancellationToken
    )
    {
        var attempt = _attempt ?? throw Invalid("The verified Host save attempt is absent.");

        // WHY: Keep ordered index access to capture final values before the next publication step.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var store = effect.View.Store;
            var locator = Locator(effect.Entry, original: false, attempt);
            effect.After = effect.Entry.State is EntityState.Deleted
                ? null
                : await store
                    .ReadPhysicalRowAsync(
                        effect.Entry.EntityType,
                        locator,
                        cancellationToken,
                        effect.Entry.Properties)
                    .ConfigureAwait(false);

            if (effect.Entry.State is EntityState.Deleted)
            {
                using var remaining = await store
                    .ReadPhysicalRowAsync(
                        effect.Entry.EntityType,
                        Locator(effect.Entry, original: true, null),
                        cancellationToken,
                        effect.Entry.Properties)
                    .ConfigureAwait(false);

                if (remaining is not null)
                {
                    throw Invalid("The selected Host deletion left its actual physical owner present.");
                }
            }
            else
            {
                var actual = effect.After ?? throw Invalid("The admitted Host write produced no physical after-image.");
                var claims = new Dictionary<IProperty, object?>();

                // WHY: Capture selected final values by index in the admitted property order before matching the owner
                // row.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var property = 0; property < effect.Entry.Properties.Count; property++)
                {
                    var selected = effect.Entry.Properties[property];

                    if (effect.Entry.IsWritten(selected)
                        && (!effect.Entry.IsUnknown(selected)
                            || attempt.Plan.Outputs.Any(slot => ReferenceEquals(slot.Entry, effect.Entry.Entry)
                                && ReferenceEquals(slot.Selection.Metadata, selected))))
                    {
                        claims.Add(selected, effect.Entry.FinalValue(selected, attempt));
                    }
                }

                if (!await store
                    .MatchAsync(actual, claims, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The native Host after-image differs from its frozen admitted write/output slots.");
                }
            }

            effect.Changed = effect.Before is null
                ? effect.After is not null
                : effect.After is null
                || !await store
                    .MatchAsync(effect.After, effect.Before.Values, cancellationToken)
                    .ConfigureAwait(false);

            var participates = HasDependencyDomain(effect);

            // WHY: Keep ordered index access to capture final values before the next publication step.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];
                source.After = effect.Entry.State is EntityState.Deleted
                    ? null
                    : await LogicalAsync(
                            store,
                            source.Source,
                            SourceLocator(
                                effect.Entry,
                                source.Source,
                                source.Aliases,
                                original: false,
                                attempt),
                            cancellationToken)
                        .ConfigureAwait(false);

                participates |= source.Before is not null || source.After is not null;

                if (effect.Changed
                    && GraphSourceScope.IsAuxiliary(source.Source.Kind))
                {
                    // WHY: Keep ordered index access to capture final values before the next publication step.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var parent = 0; parent < source.AuxiliaryParents.Count; parent++)
                    {
                        source.AuxiliaryParents[parent].Changed = true;
                    }
                }
            }

            // WHY: An aliased Host table can contain rows excluded from every graph source.
            // Physical persistence alone cannot advance that graph's optimistic revision.
            effect.View.Changed |= effect.Changed && participates;
        }

        // WHY: Keep ordered index access to capture final values before the next publication step.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            await IndexTrackedOriginalsAsync(_views[index], after: true, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    async ValueTask IGraphHostAdjacencyPublication.PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to finish each retained effect before advancing publication.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            await FinishSourcesAsync(_effects[index], phase, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to finish each retained effect before advancing publication.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            await FinishNonlocalSourcesAsync(_views[index], (int)phase, cancellationToken)
                .ConfigureAwait(false);

            if (phase is GraphHostAdjacencyPublicationPhase.Original)
            {
                await FinishIncidentSourcesAsync(_views[index], cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    async ValueTask IGraphHostAdjacencyPublication.CompleteAfterAsync(
        CancellationToken cancellationToken
    )
    {
        await FinishAuxiliaryParentsAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Keep ordered index access to finish retained views before releasing their suspension.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];

            if (view.Suspension is { } suspension)
            {
                await suspension
                    .CompleteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (view.Changed)
            {
                await view
                    .Store
                    .RecordInstanceChangedAsync(cancellationToken)
                    .ConfigureAwait(false);

                _executor.Changed();
            }
        }
    }

    /// <summary>Captures finite original witnesses before EF can change identities or source participation.</summary>
    internal ValueTask PrepareAsync(
        CancellationToken cancellationToken
    ) => _transition.PrepareAsync(this, cancellationToken);

    private async ValueTask RegisterDatabaseImageColumnsAsync(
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
    internal async ValueTask FinishAsync(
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

    private async ValueTask CaptureBeforeAsync(
        Effect effect,
        CancellationToken cancellationToken
    )
    {
        var entry = effect.Entry;
        var store = effect.View.Store;

        if (entry.State is not EntityState.Added
            || !UnknownLocator(entry))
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

    private async ValueTask FinishSourcesAsync(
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

    private static async ValueTask<GraphRelationalMutationRow?> LogicalAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    locator,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (result is not null)
                {
                    row.Dispose();

                    throw Invalid("A captured Host physical point has ambiguous logical source participation.");
                }

                result = row;
            }

            return result;
        }
        catch
        {
            result?.Dispose();

            throw;
        }
    }

    private static Dictionary<IProperty, object?> Locator(
        GraphHostMutationPlan.EntrySnapshot entry,
        bool original,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var properties = entry.EntityType.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("The selected Host owner has no complete physical primary locator.");

        var result = new Dictionary<IProperty, object?>(properties.Count);

        // WHY: Keep ordered index access to snapshot the physical locator in its existing coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            result.Add(
                property,
                attempt is null
                    ? entry.Value(property, original)
                    : entry.FinalValue(property, attempt));
        }

        return result;
    }

    private static Dictionary<IProperty, object?> SourceLocator(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, IProperty> aliases,
        bool original,
        GraphHostProofSaveAttempt? attempt
    )
    {
        var result = new Dictionary<IProperty, object?>();

        var properties = GraphRelationalSourceQuery.Locator(source);

        // WHY: Use indexed traversal of the property list to snapshot each physical locator coordinate in its existing
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < properties.Count; propertyIndex++)
        {
            var property = properties[propertyIndex];

            var actual = aliases[property];
            var value = attempt is null
                ? entry.Value(actual, original)
                : entry.FinalValue(actual, attempt);

            var actualMapping = actual.GetRelationalTypeMapping();
            var declaredMapping = property.GetRelationalTypeMapping();
            var provider = actualMapping.Converter?.ConvertToProvider(value) ?? value;
            result.Add(property, declaredMapping.Converter?.ConvertFromProvider(provider) ?? provider);
        }

        return result;
    }

    private static bool UnknownLocator(
        GraphHostMutationPlan.EntrySnapshot entry
    ) => entry.EntityType.FindPrimaryKey()!.Properties.Any(entry.IsUnknown);

    private void Reserve(
        long count
    )
    {
        _plan.Execution.Retain(count);
        _reserved += count;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private void Release(
        IDisposable? owned
    )
    {
        try
        {
            owned?.Dispose();
        }
        catch (Exception cleanup)
        {
            // WHY: Every owned snapshot must release after a failed Host child. The original
            // failure remains primary; successful execution promotes recorded cleanup at its boundary.
            _root.Boundary.RecordCleanup(cleanup);
        }
    }

    private async ValueTask ReleasePhysicalSetAsync(
        GraphRelationalHostPhysicalSet? owned
    )
    {
        if (owned is null)
        {
            return;
        }

        try
        {
            await owned
                .DisposeAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            _root.Boundary.RecordCleanup(cleanup);
        }
    }

    private sealed class View
    {
        public View(
            GraphRelationalMutationStore store
        )
        {
            Store = store;
            AuxiliaryParents = [];
            BeforeSources = [];
            IncidentOriginals = [];
            IncidentSets = [];
            TrackedOriginals = [];
        }

        internal GraphRelationalMutationStore Store { get; }
        internal bool Broad { get; set; }
        internal bool Nonlocal { get; set; }
        internal bool ExistingInstance { get; set; }
        internal bool Changed { get; set; }
        internal bool HasIncidentTransitions { get; set; }
        internal GraphRelationalAdjacencyState.Suspension? Suspension { get; set; }
        internal List<AuxiliaryParent> AuxiliaryParents { get; }
        internal List<GraphRelationalHostSourceBefore> BeforeSources { get; }
        internal List<IncidentOriginal> IncidentOriginals { get; }
        internal List<IncidentIdentities> IncidentSets { get; }
        internal List<TrackedOriginalSet> TrackedOriginals { get; }
    }

    private sealed class Effect
    {
        public Effect(
            View view,
            GraphHostMutationPlan.EntrySnapshot entry
        )
        {
            View = view;
            Entry = entry;
            Sources = [];
        }

        internal View View { get; }
        internal GraphHostMutationPlan.EntrySnapshot Entry { get; }
        internal GraphRelationalMutationRow? Before { get; set; }
        internal GraphRelationalMutationRow? After { get; set; }
        internal bool Changed { get; set; }
        internal List<SourceEffect> Sources { get; }
    }

    private sealed class SourceEffect
    {
        public SourceEffect(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, IProperty> aliases
        )
        {
            Source = source;
            Aliases = aliases;
            AuxiliaryParents = [];
        }

        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyDictionary<IProperty, IProperty> Aliases { get; }
        internal GraphRelationalMutationRow? Before { get; set; }
        internal GraphRelationalMutationRow? After { get; set; }
        internal GraphRelationalHostEdgeEffects.Reference? BeforeReference { get; set; }
        internal List<AuxiliaryParent> AuxiliaryParents { get; }
        internal bool Incident { get; set; }
        internal bool AdjacencyWithdrawn { get; set; }
        internal bool NodeAddressWithdrawn { get; set; }
    }
}
