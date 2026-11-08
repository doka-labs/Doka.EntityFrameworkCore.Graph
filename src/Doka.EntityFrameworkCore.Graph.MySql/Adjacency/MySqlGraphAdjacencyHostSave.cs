namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Maintains only actual affected originals around one admitted Host persistence step.</summary>
/// <remarks>All retained generation/source witnesses borrow the existing outer mutation frame.</remarks>
internal sealed partial class MySqlGraphAdjacencyHostSave : IDisposable, IGraphHostAdjacencyPreparation,
    IGraphHostAdjacencyPublication
{
    private readonly Func<GraphModelDescriptor, GraphBinding> _bind;
    private readonly bool _captureDirect;
    private readonly List<Envelope> _envelopes = [];
    private readonly List<MySqlGraphWriteProtection> _initializations = [];

    private readonly Dictionary<(GraphHostMutationPlan.EntrySnapshot, GraphHostAdjacencyBinding),
        IReadOnlyList<object>> _inputDomains = [];

    private readonly List<NodeBirth> _nodeBirths = [];
    private readonly List<Original> _originals = [];
    private readonly GraphHostMutationPlan _plan;
    private readonly List<MySqlGraphFeatureProtection.DomainResolution> _resolutions = [];
    private readonly MySqlGraphMutationScope _scope;
    private readonly GraphHostAdjacencyTransition _transition = new();
    private GraphHostProofSaveAttempt? _attempt;
    private bool _beforeComplete;
    private bool _disposed;
    private MySqlGraphNativeProofGuard? _guard;

    private Dictionary<(Envelope, GraphSourceDescriptor),
            MySqlGraphWriteProtection.LifecycleEvidence.NodeSourceBaseline>?
        _nodeBirthBaselines;

    private long _reserved;
    private List<(Envelope Envelope, MySqlGraphWriteProtection.ProtectedRow Node)>? _retiringNodes;

    internal MySqlGraphAdjacencyHostSave(
        MySqlGraphMutationScope scope,
        GraphHostMutationPlan plan,
        Func<GraphModelDescriptor, GraphBinding> bind
    )
    {
        _scope = scope;
        _plan = plan;
        _bind = bind;
        _captureDirect = MySqlGraphMutationGroup.Find(scope.Binding)
            ?.CaptureDirect is true;
    }

    /// <summary>Releases client witnesses after outer reconciliation; never releases Host locks or commits.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _envelopes.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_envelopes[index].Protection, failure);
        }

        for (var index = _initializations.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_initializations[index], failure);
        }

        for (var index = _resolutions.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_resolutions[index], failure);
        }

        _envelopes.Clear();
        _originals.Clear();
        _nodeBirths.Clear();
        _retiringNodes?.Clear();
        _nodeBirthBaselines?.Clear();
        _initializations.Clear();
        _resolutions.Clear();
        _inputDomains.Clear();
        failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, _reserved, failure);
        _reserved = 0;
        GraphReadCleanup.Throw(failure);
    }

    async ValueTask IGraphHostAdjacencyPreparation.CaptureBeforeAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();
        var guard = _guard;

        // WHY: CaptureBeforeAsync walks _plan.Domains in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var domainIndex = 0; domainIndex < _plan.Domains.Count; domainIndex++)
        {
            var domain = _plan.Domains[domainIndex];

            if (domain.Binding.Source is not null
                || domain.Binding.Definition.Adjacency is null)
            {
                continue;
            }

            // WHY: A declared nonlocal dependency can change source membership without a node
            // or edge tracker entry. Its complete declared domain is the available impact bound.
            var binding = _bind(domain.Binding.Definition);
            var key = MySqlGraphHostProofStore.ComposeDomain(domain.Binding.InputKey, domain.Components);
            var envelope = await EnvelopeAsync(binding, key, guard, cancellationToken)
                .ConfigureAwait(false);

            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (source.Kind is not GraphSourceKind.Edge
                    || !envelope.DependentSources.Add(source))
                {
                    continue;
                }

                Retain(1);
                var addresses = await envelope
                    .Protection
                    .CaptureHostDomainAddressesAsync(source, cancellationToken)
                    .ConfigureAwait(false);

                for (var addressIndex = 0; addressIndex < addresses.Count; addressIndex++)
                {
                    await CaptureOriginalAsync(envelope, source, addresses[addressIndex].Address, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        // WHY: CaptureBeforeAsync walks _plan.Entries in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: CaptureBeforeAsync walks entry.AdjacencyBindings in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (NewInstance(entry, selected))
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken)
                    .ConfigureAwait(false);

                for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
                {
                    var key = keys[keyIndex];
                    var envelope = await EnvelopeAsync(binding, key, guard, cancellationToken)
                        .ConfigureAwait(false);

                    var impact = GraphHostAdjacencyTransition.Impact(entry, selected);

                    if (impact is GraphHostAdjacencyImpact.Original)
                    {
                        if (entry.State is not EntityState.Added)
                        {
                            await CaptureOriginalAsync(
                                    envelope,
                                    selected.Source,
                                    Address(entry, selected, null, original: true),
                                    cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                    else if (impact is GraphHostAdjacencyImpact.Instance)
                    {
                        envelope.VerifyInstance = true;
                        var instance = await envelope
                            .Protection
                            .CaptureHostPointAsync(
                                selected.Source,
                                Address(entry, selected, null, original: true),
                                before: true,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (instance is null)
                        {
                            continue;
                        }

                        // WHY: Lifecycle/participation changes affect all originals of this actual
                        // instance. Ordinary version-only writes never enter this wider impact path.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
                        {
                            var source = binding.Descriptor.Sources[sourceIndex];

                            if (source.Kind is not GraphSourceKind.Edge)
                            {
                                continue;
                            }

                            var addresses = await envelope
                                .Protection
                                .CaptureHostInstanceAddressesAsync(
                                    instance,
                                    source,
                                    cancellationToken)
                                .ConfigureAwait(false);

                            for (var addressIndex = 0; addressIndex < addresses.Count; addressIndex++)
                            {
                                await CaptureOriginalAsync(
                                        envelope,
                                        source,
                                        addresses[addressIndex].Address,
                                        cancellationToken)
                                    .ConfigureAwait(false);
                            }
                        }
                    }
                    else if (impact is GraphHostAdjacencyImpact.NodeBirth)
                    {
                        if (TryCanonicalNode(entry, selected, out var canonical))
                        {
                            var absence = await envelope
                                .Protection
                                .Lifecycle
                                .ObserveAbsenceAsync(
                                    selected.Source,
                                    canonical,
                                    cancellationToken)
                                .ConfigureAwait(false);

                            if (absence is not null)
                            {
                                Retain(1);
                                _nodeBirths.Add(new NodeBirth(entry, selected, envelope, absence, null));
                            }
                        }
                        else if (binding.Descriptor.Adjacency?.Tables.Any(table =>
                            table.Role is GraphAdjacencyTableRole.CompactNode) is true)
                        {
                            var baselineKey = (envelope, selected.Source);

                            if (_nodeBirthBaselines?.GetValueOrDefault(baselineKey) is not { } baseline)
                            {
                                baseline = await envelope
                                    .Protection
                                    .Lifecycle
                                    .ObserveSourceBaselineAsync(
                                        selected.Source,
                                        cancellationToken)
                                    .ConfigureAwait(false);

                                Retain(1);
                                (_nodeBirthBaselines ??= []).Add(baselineKey, baseline);
                            }

                            Retain(1);
                            _nodeBirths.Add(new NodeBirth(entry, selected, envelope, null, baseline));
                        }
                    }
                    else if (impact is GraphHostAdjacencyImpact.Incident)
                    {
                        var node = await envelope
                            .Protection
                            .CaptureHostPointAsync(
                                selected.Source,
                                Address(entry, selected, null, original: true),
                                before: true,
                                cancellationToken)
                            .ConfigureAwait(false);

                        if (node is not null)
                        {
                            if (entry.State is EntityState.Deleted
                                && envelope.Protection.GenerationState.RetiringOnlineGenerations.Count != 0)
                            {
                                Retain(1);
                                (_retiringNodes ??= []).Add((envelope, node));
                            }

                            var affected = await envelope
                                .Protection
                                .CaptureHostIncidentAddressesAsync(
                                    node,
                                    cancellationToken)
                                .ConfigureAwait(false);

                            for (var index = 0; index < affected.Count; index++)
                            {
                                await CaptureOriginalAsync(
                                        envelope,
                                        affected[index].Source,
                                        affected[index].Address,
                                        cancellationToken)
                                    .ConfigureAwait(false);
                            }
                        }
                    }
                }
            }
        }

        // WHY: Capture every before image first. Deleting a source's old contribution must
        // not change the applicability observation used by a later entry in the same save.
        guard?.SealSourceBefore();
    }

    async ValueTask IGraphHostAdjacencyPreparation.WithdrawBeforeAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: WithdrawBeforeAsync walks _originals in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _originals.Count; index++)
        {
            var original = _originals[index];

            if (original.Envelope.Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveOriginalAsync(
                        original.Envelope.Protection,
                        original.Row.Source,
                        original.Row.Root,
                        original.Row.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (_retiringNodes is { } retiring)
        {
            // WHY: Capture every before-image and validate current originals first. Obsolete
            // compact owners can then withdraw before the Host's physical node cascade, even
            // when an earlier cleanup batch already deleted their last orientation.
            for (var index = 0; index < retiring.Count; index++)
            {
                await MySqlGraphAdjacencyStore
                    .WithdrawRetiringNodeAsync(
                        retiring[index].Envelope.Protection,
                        retiring[index].Node,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        _beforeComplete = true;
    }

    ValueTask IGraphHostAdjacencyPublication.CaptureAfterAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The shared portable contract performs IO; this native branch only validates existing ownership.

        Validate();

        return ValueTask.CompletedTask;
    }

    async ValueTask IGraphHostAdjacencyPublication.PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    )
    {
        var attempt = _attempt ?? throw Invalid("The verified Host persistence attempt is absent.");

        if (phase is GraphHostAdjacencyPublicationPhase.Instance)
        {
            await VerifyNewInstancesAsync(attempt, cancellationToken)
                .ConfigureAwait(false);

            // WHY: PublishAfterAsync walks _envelopes in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _envelopes.Count; index++)
            {
                var envelope = _envelopes[index];

                if (envelope.VerifyInstance
                    && !await _scope
                        .TryVerifyEndingInstanceAsync(envelope.Protection, cancellationToken)
                        .ConfigureAwait(false))
                {
                    await envelope
                        .Protection
                        .RequireHostInstanceAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return;
        }

        if (phase is GraphHostAdjacencyPublicationPhase.Node)
        {
            await PublishNodeBirthsAsync(attempt, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (phase is not GraphHostAdjacencyPublicationPhase.Original)
        {
            return;
        }

        var guard = _guard;
        var stored = new HashSet<RowIdentity>();

        // WHY: PublishAfterAsync walks _envelopes in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var envelopeIndex = 0; envelopeIndex < _envelopes.Count; envelopeIndex++)
        {
            var envelope = _envelopes[envelopeIndex];

            foreach (var source in envelope.DependentSources)
            {
                var addresses = await envelope
                    .Protection
                    .CaptureHostDomainAddressesAsync(source, cancellationToken)
                    .ConfigureAwait(false);

                for (var addressIndex = 0; addressIndex < addresses.Count; addressIndex++)
                {
                    await PutCurrentAsync(
                            envelope,
                            source,
                            addresses[addressIndex].Address,
                            stored,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        // WHY: Incident originals may not themselves be tracked Host writes. Re-read their
        // protected actual physical addresses, rather than fabricate entries for them.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _originals.Count; index++)
        {
            var original = _originals[index];
            await PutCurrentAsync(
                    original.Envelope,
                    original.Row.Source,
                    original.Address,
                    stored,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: PublishAfterAsync walks _plan.Entries in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            if (entry.State is EntityState.Deleted)
            {
                continue;
            }

            // WHY: PublishAfterAsync walks entry.AdjacencyBindings in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (selected.Source.Kind is not GraphSourceKind.Edge)
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken, attempt)
                    .ConfigureAwait(false);

                for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
                {
                    var key = keys[keyIndex];
                    var envelope = await EnvelopeAsync(binding, key, guard, cancellationToken)
                        .ConfigureAwait(false);

                    await PutCurrentAsync(
                            envelope,
                            selected.Source,
                            Address(entry, selected, attempt, original: false),
                            stored,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        if (_captureDirect)
        {
            // WHY: PublishAfterAsync walks _originals in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _originals.Count; index++)
            {
                var original = _originals[index];

                if (!stored.Contains(RowIdentity.Create(original.Envelope, original.Row.Source, original.Row)))
                {
                    var before = original.Envelope.DirectBefore?.GetValueOrDefault(
                        RowIdentity.Create(original.Envelope, original.Row.Source, original.Row));

                    if (before is not null)
                    {
                        await MySqlGraphEdgeWriter
                            .PublishHostChangeAsync(
                                original.Envelope.Protection,
                                before,
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        var completedRecords = stored.Count;
        stored.Clear();
        Release(completedRecords);
    }

    // WHY: Native publication has already completed; the shared portable contract still needs its IO token.
    ValueTask IGraphHostAdjacencyPublication.CompleteAfterAsync(
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;

    /// <summary>Acquires every known old/new generation envelope before actual source point locks.</summary>
    internal async ValueTask PrepareEnvelopesAsync(
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        Validate();

        // WHY: PrepareEnvelopesAsync walks _plan.Domains in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _plan.Domains.Count; index++)
        {
            var domain = _plan.Domains[index];

            if (domain.Binding.Source is null
                && domain.Binding.Definition.Adjacency is not null)
            {
                var key = MySqlGraphHostProofStore.ComposeDomain(domain.Binding.InputKey, domain.Components);
                _ = await EnvelopeAsync(_bind(domain.Binding.Definition), key, guard, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // WHY: PrepareEnvelopesAsync walks _plan.Entries in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: PrepareEnvelopesAsync walks entry.AdjacencyBindings in stored order, completing each native
            // operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < entry.AdjacencyBindings.Count; index++)
            {
                var selected = entry.AdjacencyBindings[index];

                if (NewInstance(entry, selected))
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken)
                    .ConfigureAwait(false);

                for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
                {
                    _ = await EnvelopeAsync(binding, keys[keyIndex], guard, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Captures affected source points and incident ranges before removing any derived row.</summary>
    internal async ValueTask PrepareBeforeAsync(
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        _guard = guard;

        try
        {
            await _transition
                .PrepareAsync(this, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _guard = null;
        }
    }

    /// <summary>Reconciles actual persisted points only after generated output and effect verification.</summary>
    internal async ValueTask MaintainAfterAsync(
        GraphHostProofSaveAttempt attempt,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        _attempt = attempt;
        _guard = guard;

        try
        {
            await _transition
                .CompleteAsync(this, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _attempt = null;
            _guard = null;
        }
    }

    private async ValueTask PublishNodeBirthsAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        // WHY: PublishNodeBirthsAsync walks _nodeBirths in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _nodeBirths.Count; index++)
        {
            var birth = _nodeBirths[index];
            var row = await birth
                .Envelope
                .Protection
                .CaptureHostPointAsync(
                    birth.Selected.Source,
                    Address(birth.Entry, birth.Selected, attempt, original: false),
                    before: false,
                    cancellationToken)
                .ConfigureAwait(false);

            if (row is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutLifecycleNodeAsync(
                        birth.Envelope.Protection,
                        row,
                        cancellationToken,
                        inserted: true,
                        absence: birth.Absence,
                        baseline: birth.Baseline)
                    .ConfigureAwait(false);
            }
        }
    }

    private static bool TryCanonicalNode(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        out object canonical
    )
    {
        var key = selected.Source.Key ?? throw Invalid("An Added node has no complete canonical source key.");
        var components = new object?[key.Components.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];

            if (component.Property is not { } property)
            {
                components[index] = component.Literal!.Value;
                continue;
            }

            var actual = selected.Properties.GetValueOrDefault(property.Metadata)
                ?? throw Invalid("An Added node has no actual alias for its canonical coordinate.");

            if (entry.IsUnknown(actual))
            {
                canonical = null!;

                return false;
            }

            components[index] = entry.Value(actual, original: false);
        }

        canonical = MySqlGraphHostProofStore.ComposeDomain(key, components);

        return true;
    }

    /// <summary>Checks the actual live protections before lending the Host child.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _scope.Validate(_scope.Execution.CancellationToken);

        // WHY: Validate each captured adjacency envelope before its protected state is reused.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _envelopes.Count; index++)
        {
            _envelopes[index]
                .Protection
                .Validate();
        }

        // WHY: Validate each initialization owner before its protected state is reused.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _initializations.Count; index++)
        {
            _initializations[index]
                .Validate();
        }
    }

    /// <summary>Combines the actual held generation/source barriers after outer compensation.</summary>
    internal bool ReconcileRollback()
    {
        var retained = true;

        // WHY: Combine rollback evidence in captured envelope order without reopening an owner.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < _envelopes.Count; index++)
        {
            retained &= _envelopes[index]
                    .Protection
                    .ReconcileRollback()
                is MySqlGraphProtectionRollback.NativeLocksRetained;
        }

        // WHY: Combine initialization rollback evidence in its original ownership order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < _initializations.Count; index++)
        {
            retained &= _initializations[index]
                    .ReconcileRollback()
                is MySqlGraphProtectionRollback.NativeLocksRetained;
        }

        return retained;
    }

    private async ValueTask VerifyNewInstancesAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        // WHY: Release _plan.Entries entries in traversal order and merge each cleanup failure before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: Release entry.AdjacencyBindings entries in traversal order and merge each cleanup failure before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (!NewInstance(entry, selected)
                    || selected.Definition.Adjacency is null)
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken, attempt)
                    .ConfigureAwait(false);

                for (var index = 0; index < keys.Count; index++)
                {
                    var protection = await MySqlGraphWriteProtection
                        .UninitializedHostAsync(
                            _scope,
                            binding,
                            keys[index],
                            this,
                            cancellationToken)
                        .ConfigureAwait(false);

                    var adopted = false;
                    var reserved = false;
                    Exception? primaryFailure = null;

                    try
                    {
                        Retain(1);
                        reserved = true;
                        _initializations.Add(protection);
                        adopted = true;
                    }
                    catch (Exception primary)
                    {
                        primaryFailure = primary;
                        _scope.Boundary.RecordPrimary(primary);

                        throw;
                    }
                    finally
                    {
                        if (!adopted)
                        {
                            var failure = GraphReadCleanup.Capture(protection, primaryFailure);

                            if (reserved)
                            {
                                _reserved--;
                                failure = MySqlGraphMutationCleanup.Release(
                                    _scope.Boundary,
                                    _scope.Execution,
                                    1,
                                    failure);
                            }

                            if (!ReferenceEquals(failure, primaryFailure))
                            {
                                GraphReadCleanup.Throw(failure);
                            }
                        }
                    }
                }
            }
        }
    }

    private static bool NewInstance(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected
    ) => entry.State is EntityState.Added
        && selected.Source.Kind is GraphSourceKind.Instance
        && selected.Definition.HostReadProofs.Count == 0;

    private async ValueTask<Envelope> EnvelopeAsync(
        GraphBinding binding,
        object key,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        var selected = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(value => value is not null);

        var parts = selected is null
            ? [(byte)1]
            : MySqlGraphProjection.Split(selected, key);

        // WHY: Search the captured envelopes for the same binding before preparing another scope.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _envelopes.Count; index++)
        {
            var existing = _envelopes[index];

            if (ReferenceEquals(existing.Binding, binding)
                && ExactParts(selected, existing.Parts, parts))
            {
                return existing;
            }
        }

        var protection = await MySqlGraphWriteProtection
            .HostAsync(
                _scope,
                binding,
                key,
                this,
                binding.Descriptor.HostReadProofs.Count != 0
                    ? guard
                    : null,
                cancellationToken)
            .ConfigureAwait(false);

        var adopted = false;
        var reserved = false;
        Exception? primaryFailure = null;

        try
        {
            // WHY: Reuse a matching captured graph envelope before constructing another adjacency owner.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _envelopes.Count; index++)
            {
                var existing = _envelopes[index];

                if (ReferenceEquals(existing.Binding, binding)
                    && ExactParts(selected, existing.Parts, protection.HostScopeValues))
                {
                    return existing;
                }
            }

            if (_beforeComplete)
            {
                throw Invalid("The persisted Host effect entered a graph domain outside its native before envelope.");
            }

            Retain(1);
            reserved = true;
            var envelope = new Envelope(binding, protection.HostScopeValues.ToArray(), protection);
            _envelopes.Add(envelope);
            adopted = true;

            return envelope;
        }
        catch (Exception primary)
        {
            primaryFailure = primary;
            _scope.Boundary.RecordPrimary(primary);

            throw;
        }
        finally
        {
            if (!adopted)
            {
                // WHY: HostAsync already owns charged native witnesses. A budget/allocation
                // failure during publication must not leave that owner outside the cleanup list.
                var failure = GraphReadCleanup.Capture(protection, primaryFailure);

                if (reserved)
                {
                    _reserved--;
                    failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, 1, failure);
                }

                if (!ReferenceEquals(failure, primaryFailure))
                {
                    GraphReadCleanup.Throw(failure);
                }
            }
        }
    }

    private async ValueTask CaptureOriginalAsync(
        Envelope envelope,
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> address,
        CancellationToken cancellationToken
    )
    {
        var row = await envelope
            .Protection
            .CaptureHostPointAsync(source, address, before: true, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        Retain(2);
        var identity = RowIdentity.Create(envelope, source, row);

        if (envelope.Before.Add(identity))
        {
            _originals.Add(new Original(envelope, row, address));

            if (_captureDirect)
            {
                var before = await MySqlGraphEdgeWriter
                    .CaptureHostBeforeAsync(
                        envelope.Protection,
                        row,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (before is not null)
                {
                    Retain(1);
                    (envelope.DirectBefore ??= []).Add(identity, before);
                }
            }
        }
        else
        {
            Release(2);
        }
    }

    private async ValueTask PutCurrentAsync(
        Envelope envelope,
        GraphSourceDescriptor source,
        Dictionary<IProperty, object?> address,
        HashSet<RowIdentity> stored,
        CancellationToken cancellationToken
    )
    {
        var row = await envelope
            .Protection
            .CaptureHostPointAsync(source, address, before: false, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        Retain(1);

        var identity = RowIdentity.Create(envelope, source, row);

        if (stored.Add(identity))
        {
            // WHY: Endpoint resolution revalidates final participation. A node withdrawal with
            // surviving originals rejects the Host unit; it is not an implicit Detach operation.
            if (envelope.Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        envelope.Protection,
                        source,
                        row.Root,
                        row.Values,
                        cancellationToken,
                        republish: true)
                    .ConfigureAwait(false);
            }

            if (_captureDirect)
            {
                await MySqlGraphEdgeWriter
                    .PublishHostChangeAsync(
                        envelope.Protection,
                        envelope.DirectBefore?.GetValueOrDefault(identity),
                        row,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            Release(1);
        }
    }

    private async ValueTask<IReadOnlyList<object>> DomainsAsync(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphBinding binding,
        CancellationToken cancellationToken,
        GraphHostProofSaveAttempt? attempt = null
    )
    {
        if (attempt is null
            && _inputDomains.TryGetValue((entry, selected), out var cached))
        {
            return cached;
        }

        var keys = await ResolveDomainsAsync(entry, selected, binding, attempt, cancellationToken)
            .ConfigureAwait(false);

        if (attempt is null)
        {
            Retain(checked(1L + keys.Count));
            _inputDomains.Add((entry, selected), keys);
        }

        return keys;
    }

    private async ValueTask<IReadOnlyList<object>> ResolveDomainsAsync(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphBinding binding,
        GraphHostProofSaveAttempt? attempt,
        CancellationToken cancellationToken
    )
    {
        var source = selected.Source;

        if (binding.Descriptor.FixedInstanceKey is { } fixedKey)
        {
            return [fixedKey];
        }

        var key = source.GraphKey;
        var inherited = key is null;
        key ??= GraphSourceScope.OwnerRole(source)
                .KeyBinding
            ?? throw Invalid("The selected Host source has no complete scope or owner key.");

        object? Read(
            IProperty property
        )
        {
            var actual = selected.Properties.GetValueOrDefault(property)
                ?? throw Invalid("The selected Host source has no actual alias for its domain coordinate.");

            if (attempt is null
                && entry.State is not EntityState.Deleted
                && entry.IsUnknown(actual))
            {
                throw Invalid("An unknown graph domain requires qualified parent protection before Host persistence.");
            }

            return attempt is not null
                ? entry.FinalValue(actual, attempt)
                : entry.Value(actual, original: entry.State is EntityState.Deleted);
        }

        var components = key
            .Components
            .Select(component => component.Property is { } property
                ? Read(property.Metadata)
                : component.Literal!.Value)
            .ToArray();

        var value = MySqlGraphHostProofStore.ComposeDomain(key, components);

        if (!inherited)
        {
            // A moved original needs both old and new envelopes before EF can change its scope.
            if (attempt is null
                && entry.State is EntityState.Modified)
            {
                var old = key
                    .Components
                    .Select(component => component.Property is { } property
                        ? entry.Value(selected.Properties[property.Metadata], original: true)
                        : component.Literal!.Value)
                    .ToArray();

                return ExactParts(key, old, components)
                    ? [value]
                    : [MySqlGraphHostProofStore.ComposeDomain(key, old), value];
            }

            return [value];
        }

        var current = await OwnResolutionAsync(binding, source, value, cancellationToken)
            .ConfigureAwait(false);

        if (attempt is null
            && entry.State is EntityState.Modified)
        {
            var old = key
                .Components
                .Select(component => component.Property is { } property
                    ? entry.Value(selected.Properties[property.Metadata], original: true)
                    : component.Literal!.Value)
                .ToArray();

            if (!ExactParts(key, old, components))
            {
                // WHY: Owner moves can span two graph domains. Both actual parent closures
                // must be held before EF changes the inherited original's foreign key.
                var previous = await OwnResolutionAsync(
                        binding,
                        source,
                        MySqlGraphHostProofStore.ComposeDomain(key, old),
                        cancellationToken)
                    .ConfigureAwait(false);

                Retain(checked(previous.Count + current.Count));
                var combined = new object[checked(previous.Count + current.Count)];

                for (var index = 0; index < previous.Count; index++)
                {
                    combined[index] = previous[index];
                }

                for (var index = 0; index < current.Count; index++)
                {
                    combined[previous.Count + index] = current[index];
                }

                return combined;
            }
        }

        return current;
    }

    private async ValueTask<IReadOnlyList<object>> OwnResolutionAsync(
        GraphBinding binding,
        GraphSourceDescriptor source,
        object value,
        CancellationToken cancellationToken
    )
    {
        var resolution = await MySqlGraphFeatureProtection
            .ResolveDomainsAsync(
                _scope,
                binding,
                source,
                value,
                cancellationToken)
            .ConfigureAwait(false);

        var reserved = false;

        try
        {
            Retain(1);
            reserved = true;
            _resolutions.Add(resolution);
        }
        catch (Exception primary)
        {
            _scope.Boundary.RecordPrimary(primary);
            var failure = GraphReadCleanup.Capture(resolution, primary);

            if (reserved)
            {
                _reserved--;
                failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, 1, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }

        return resolution.Domains;
    }

    private static Dictionary<IProperty, object?> Address(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphHostProofSaveAttempt? attempt,
        bool original
    )
    {
        var locator = selected.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A Host adjacency source has no complete physical primary key.");

        var values = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: Address checks locator in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];
            var actual = selected.Properties.GetValueOrDefault(property)
                ?? throw Invalid("An actual Host entry cannot project the selected physical source address.");

            values.Add(
                property,
                attempt is null
                    ? entry.Value(actual, original)
                    : entry.FinalValue(actual, attempt));
        }

        return values;
    }

    private static bool ExactParts(
        GraphKeyDescriptor? key,
        object?[] first,
        IReadOnlyList<object?> second
    )
    {
        if (first.Length != second.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var mapping = key
                ?.Components[index]
                .Property
                ?.Metadata
                .GetRelationalTypeMapping();

            var converter = mapping?.Converter;
            var left = converter is null
                ? first[index]
                : converter.ConvertToProvider(first[index]);

            var right = converter is null
                ? second[index]
                : converter.ConvertToProvider(second[index]);

            if (!ProviderEquals(left, right))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ProviderEquals(
        object? first,
        object? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        (byte[] a, byte[] b) => a
            .AsSpan()
            .SequenceEqual(b),
        (byte
            or sbyte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or decimal
            or Guid
            or DateTime
            or DateTimeOffset
            or TimeSpan
            or bool
            or float
            or double, not null) => first.Equals(second),
        _ => ReferenceEquals(first, second),
    };

    private void Retain(
        long count
    )
    {
        _scope.Execution.Retain(count);
        _reserved = checked(_reserved + count);
    }

    private void Release(
        long count
    )
    {
        _scope.Execution.Release(count);
        _reserved -= count;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed record Envelope(
        GraphBinding Binding,
        object?[] Parts,
        MySqlGraphWriteProtection Protection
    )
    {
        internal bool VerifyInstance { get; set; }
        internal HashSet<RowIdentity> Before { get; } = [];
        internal Dictionary<RowIdentity, IMySqlGraphHostEdgeBefore>? DirectBefore { get; set; }
        internal HashSet<GraphSourceDescriptor> DependentSources { get; } = [];
    }

    private sealed record NodeBirth(
        GraphHostMutationPlan.EntrySnapshot Entry,
        GraphHostAdjacencyBinding Selected,
        Envelope Envelope,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeAbsence? Absence,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeSourceBaseline? Baseline
    );

    private sealed record Original(
        Envelope Envelope,
        MySqlGraphWriteProtection.ProtectedRow Row,
        Dictionary<IProperty, object?> Address
    );

    /// <summary>Retains the actual Host envelope and decoder occurrence around the shared stored-row key.</summary>
    private sealed record RowIdentity(MySqlGraphStoredRowIdentity Identity)
    {
        internal static RowIdentity Create(
            Envelope envelope,
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection.ProtectedRow row
        )
        {
            var definition = envelope.Binding.Descriptor;
            var slot = definition.Adjacency is { } adjacency
                ? adjacency.Originals.Single(value =>
                        value.SourcePaths.Contains(source.Path, StringComparer.Ordinal))
                    .Slot
                : definition
                    .Sources
                    .ToList()
                    .IndexOf(source);

            return new RowIdentity(MySqlGraphStoredRowIdentity.Create(envelope, slot, source, row));
        }
    }
}
