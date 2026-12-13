namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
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

    // WHY: Native publication has already completed; the shared portable contract still needs its IO token.
    ValueTask IGraphHostAdjacencyPublication.CompleteAfterAsync(
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;

    /// <summary>Acquires every known old/new generation envelope before actual source point locks.</summary>
    internal async Task<MySqlGraphWriteProtection.HostBatch?> PrepareEnvelopesAsync(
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
                var binding = _bind(domain.Binding.Definition);
                var key = Instance(
                    binding,
                    MySqlGraphHostProofStore.ComposeDomain(domain.Binding.InputKey, domain.Components));

                _ = await EnvelopeAsync(binding, key, guard, cancellationToken)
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

                foreach (var key in keys)
                {
                    _ = await EnvelopeAsync(binding, key, guard, cancellationToken)
                        .ConfigureAwait(false);
                }

                // WHY: Admission checks every frozen entry against this exact physical scope.
                // Added nodes retain their point and lifecycle proofs within the same envelope.
                if (entryIndex == 0
                    && index == 0
                    && BindAdditions() is { } batch)
                {
                    _preparedAdditions = batch;

                    return batch;
                }
            }
        }

        return null;
    }

    /// <summary>Captures affected source points and incident ranges before removing any derived row.</summary>
    internal async Task PrepareBeforeAsync(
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
    internal async Task MaintainAfterAsync(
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

    private async Task PublishNodeBirthsAsync(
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
                    ReadAddress(birth.Entry, birth.Selected, attempt, original: false),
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

    private async Task VerifyNewInstancesAsync(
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

                foreach (var key in keys)
                {
                    var protection = await MySqlGraphWriteProtection
                        .UninitializedHostAsync(
                            _scope,
                            binding,
                            key,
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

    private static GraphInstanceKey Instance(
        GraphBinding binding,
        object value
    ) => GraphInstanceKey.FromTracked(binding.Descriptor.GraphKeyType, value);
}
