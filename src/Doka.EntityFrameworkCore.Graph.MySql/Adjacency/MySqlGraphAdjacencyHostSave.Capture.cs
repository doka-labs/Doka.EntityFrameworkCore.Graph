namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    async ValueTask IGraphHostAdjacencyPreparation.CaptureBeforeAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered native awaits in one state machine; an async impact dispatcher would add a
        // suspended state-machine owner per entry. Impact policy belongs to GraphHostAdjacencyTransition.
        Validate();
        if (_preparedAdditions is { HasNodes: false })
        {
            return;
        }

        var guard = _guard;

        if (_captureDirect
            && guard is null
            && _plan.Domains.Count == 0
            && _plan.Entries is [{ State: EntityState.Deleted } entryToRemove]
            && _envelopes is [{ DependentSources.Count: 0, Binding.Descriptor.Adjacency: null } owner]
            && ReferenceEquals(_scope.Binding.Descriptor, owner.Binding.Descriptor)
            && owner.Protection.BindHostBatch(_plan, removal: true) is { } batch)
        {
            Retain(1);
            var pair = new (string Source, string Target)[1];

            if (await batch
                .CaptureRemovalAsync(entryToRemove, pair, cancellationToken)
                .ConfigureAwait(false))
            {
                _verifiedRemoval = pair;

                return;
            }

            Release(1);
        }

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
            var key = Instance(
                binding,
                MySqlGraphHostProofStore.ComposeDomain(domain.Binding.InputKey, domain.Components));

            var envelope = await EnvelopeAsync(binding, key, guard, cancellationToken)
                .ConfigureAwait(false);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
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

            if (_preparedAdditions is not null
                && MySqlGraphWriteProtection.HostBatch.IsEdge(entry))
            {
                continue;
            }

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

                foreach (var key in keys)
                {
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
                                    ReadAddress(entry, selected, null, original: true),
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
                                ReadAddress(entry, selected, null, original: true),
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
                                    GraphSourceKey.FromTracked(binding.Descriptor.NodeKeyType, canonical),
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
                                ReadAddress(entry, selected, null, original: true),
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
}
