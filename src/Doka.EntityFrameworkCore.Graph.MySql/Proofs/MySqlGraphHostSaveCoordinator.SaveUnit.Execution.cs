namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed partial class SaveUnit
    {
        /// <inheritdoc />

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its
        // own async helper would allocate that helper's state machine on every suspending call.
        public async ValueTask<int> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            PrepareNativeFrame(scope, cancellationToken);
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_guard is { } preparedGuard)
            {
                await preparedGuard
                    .PrepareNativeAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            List<MySqlGraphHostDomainProtection.DomainRequest> requests = [];

            // WHY: ExecuteAsync walks _plan.Domains in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Domains.Count; index++)
            {
                var domain = _plan.Domains[index];
                var binding = Bind(domain.Binding.Definition);

                var input = MySqlGraphHostProofStore.ComposeDomain(
                    domain.Binding.InputKey,
                    domain.Components);

                var addresses = Addresses(domain);

                if (domain.Binding.RequiresOwnerResolution)
                {
                    var resolution = await (_guard ?? throw Invariant("A proof input lost its native guard."))
                        .ResolveDomainsAsync(
                            binding,
                            domain.Binding.Source ?? throw Invariant("An inherited input omits its actual source."),
                            GraphSourceKey.FromTracked(domain.Binding.InputKey.CanonicalType, input),
                            cancellationToken)
                        .ConfigureAwait(false);

                    AdoptResolution(scope, resolution);

                    foreach (var resolvedDomain in resolution.Domains)
                    {
                        AddResolvedRequest(requests, domain, binding, resolvedDomain, addresses);
                    }
                }
                else
                {
                    AddResolvedRequest(
                        requests,
                        domain,
                        binding,
                        GraphInstanceKey.FromTracked(binding.Descriptor.GraphKeyType, input),
                        addresses);
                }
            }

            // WHY: Only proof inputs can require early subtype evidence. Defer point-effect objects
            // when the entire save may be verified by one bounded plan after envelope acquisition.
            var deferPoints = _plan.Domains.Count == 0
                && _plan.Entries.Count != 0
                && scope.Execution.RemainingRetainedRecords is null
                && MySqlGraphMutationGroup.Find(scope.Binding)
                    ?.CaptureDirect is true;

            if (!deferPoints)
            {
                var footprints = CaptureEffectFootprints();

                // WHY: ExecuteAsync walks _plan.Entries in stored order, completing each native operation before
                // advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _plan.Entries.Count; index++)
                {
                    var entry = _plan.Entries[index];
                    var effect = new Effect(
                        entry,
                        scope,
                        footprints.GetValueOrDefault(entry) ?? []);

                    _effects.Add(effect);
                    _effectByEntry.Add(entry, effect);
                    if (effect.RequiresEarlyBefore)
                    {
                        await effect
                            .ObserveBeforeAsync(cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            RetainResolved(checked(2L * requests.Count));
            var protectedRequests = new List<MySqlGraphHostDomainProtection.DomainRequest>(requests.Count);
            var protectedInputs = new List<GraphHostMutationPlan.DomainSnapshot>(requests.Count);

            for (var index = 0; index < requests.Count; index++)
            {
                var request = requests[index];
                var input = _resolvedInputs[index];
                var effect = _effectByEntry[input.Entry];

                // WHY: A genuinely absent sibling owner is neither B nor P. Keep its native
                // gap receipt until after-effect subtype exclusion and unchanged absence both hold.
                var absence = effect.RequiresEarlyBefore && effect.CanExcludeMissingOwner(input.Binding)
                    ? await MySqlGraphHostDomainProtection
                        .TryAcquireOwnerAbsenceAsync(
                            scope,
                            request,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : null;

                if (absence is not null)
                {
                    AdoptAbsence(scope, absence, new Excluded(effect, input.Binding));
                }
                else
                {
                    protectedRequests.Add(request);
                    protectedInputs.Add(input);
                }
            }

            var (state, protectedGuard) = JoinProofProtection(scope, protectedRequests.Count);

            if (protectedGuard is not null)
            {
                await protectedGuard
                    .ProtectAsync(
                        protectedRequests,
                        _domainResolutions,
                        _ownerAbsences,
                        cancellationToken)
                    .ConfigureAwait(false);

                for (var index = 0; index < protectedRequests.Count; index++)
                {
                    _observations.Add(new Observation(protectedInputs[index], protectedGuard.Observations[index]));
                }
            }

            _adjacency = new MySqlGraphAdjacencyHostSave(scope, _plan, Bind);
            var batch = await _adjacency
                .PrepareEnvelopesAsync(protectedGuard, cancellationToken)
                .ConfigureAwait(false);

            if (batch is not null)
            {
                await batch
                    .ProtectAsync(_plan, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (batch is null or { HasNodes: true })
            {
                if (deferPoints)
                {
                    // WHY: Batched edge receipts prove no node values. Preserve the full point
                    // observations for every other entry before the single Host persistence call.
                    // The indexable entry list follows the loop rule for collections that are not arrays.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < _plan.Entries.Count; index++)
                    {
                        var entry = _plan.Entries[index];

                        if (batch is null
                            || !MySqlGraphWriteProtection.HostBatch.IsEdge(entry))
                        {
                            _effects.Add(new Effect(entry, scope, []));
                        }
                    }
                }

                // WHY: Normal Host writes follow the local writer's proof-domain, generation-header,
                // original order. Only intrinsic missing-owner exclusion requires an earlier before read.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _effects.Count; index++)
                {
                    if (!_effects[index].RequiresEarlyBefore)
                    {
                        await _effects[index]
                            .ObserveBeforeAsync(cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            _owner = new NativeSaveOwner(scope, _plan.Rental, _participation, protectedGuard, _adjacency);
            _attempt = new GraphHostProofSaveAttempt(_plan.CreateSavePlan(), _owner, Execution);
            state.Install(_attempt);
            if (protectedGuard is not null
                && scope.LifecycleRetirementRows.Count != 0)
            {
                await protectedGuard
                    .PrepareRetirementsAsync(scope.LifecycleRetirementRows, cancellationToken)
                    .ConfigureAwait(false);
            }

            await _adjacency
                .PrepareFeaturesAsync(cancellationToken)
                .ConfigureAwait(false);

            await _adjacency
                .PrepareBeforeAsync(protectedGuard, cancellationToken)
                .ConfigureAwait(false);

            using var indexes = _plan.Index.Definitions.Any(GraphNodeIndexImpact.HasSynchronous)
                ? GraphNodeIndexHostSave.Create(
                    _plan,
                    Bind,
                    (change, attempt, currentCancellationToken) => _adjacency.DomainsAsync(
                        change.Entry,
                        change.Binding,
                        Bind(change.Binding.Definition),
                        currentCancellationToken,
                        attempt))
                : null;

            if (indexes is not null)
            {
                await indexes
                    .PrepareAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: The explicit Host delegate can fail before EF returns an executor handle.
            // Conservative dispatch history belongs to the existing outer boundary.
            scope.Boundary.RecordPossibleEffect();
            var result = await _saveChanges(cancellationToken)
                .ConfigureAwait(false);

            if (!_attempt.HasCapturedOutputs
                && (_plan.HasSelectedWrites || _attempt.HasObservedBatch || result != 0))
            {
                throw Invariant("The selected Host delegate did not complete its actual admitted persistence step.");
            }

            if (batch is not null)
            {
                await _adjacency
                    .VerifyAdditionsAsync(batch, _attempt, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: ExecuteAsync walks _effects in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _effects.Count; index++)
            {
                await _effects[index]
                    .VerifyAfterAsync(_attempt, cancellationToken)
                    .ConfigureAwait(false);
            }

            ValidateExcludedEffects();

            await _adjacency
                .ValidateFeaturesAsync(_attempt, cancellationToken)
                .ConfigureAwait(false);

            var advancing = AdvancingObservations();

            await _adjacency
                .MaintainAfterAsync(_attempt, protectedGuard, cancellationToken)
                .ConfigureAwait(false);

            if (protectedGuard is not null)
            {
                if (scope.LifecycleRetirementRows.Count != 0)
                {
                    await protectedGuard
                        .VerifyAndRetireAsync(advancing, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await protectedGuard
                        .VerifyAndAdvanceAsync(advancing, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (indexes is { HasChanges: true })
            {
                var indexSession = await MySqlGraphNodeIndexReadSession
                    .BorrowAsync(
                        scope,
                        Binding,
                        cancellationToken)
                    .ConfigureAwait(false);

                await using var indexSessionDisposal = indexSession.ConfigureAwait(false);

                await indexes
                    .CompleteAsync(_attempt, indexSession, cancellationToken)
                    .ConfigureAwait(false);
            }

            scope.Validate(cancellationToken);

            return result;
        }

        private void AdoptResolution(
            MySqlGraphMutationScope scope,
            MySqlGraphFeatureProtection.DomainResolution resolution
        )
        {
            try
            {
                RetainResolved(1);
                _domainResolutions.Add(resolution);
            }
            catch
            {
                try
                {
                    resolution.Dispose();
                }
                catch (Exception cleanup)
                {
                    scope.Boundary.RecordCleanup(cleanup);
                }

                throw;
            }
        }

        private void AdoptAbsence(
            MySqlGraphMutationScope scope,
            MySqlGraphHostDomainProtection.OwnerAbsence absence,
            Excluded excluded
        )
        {
            try
            {
                RetainResolved(2);
                _ownerAbsences.Add(absence);
                _excluded.Add(excluded);
            }
            catch
            {
                try
                {
                    absence.Dispose();
                }
                catch (Exception cleanup)
                {
                    scope.Boundary.RecordCleanup(cleanup);
                }

                throw;
            }
        }
    }
}
