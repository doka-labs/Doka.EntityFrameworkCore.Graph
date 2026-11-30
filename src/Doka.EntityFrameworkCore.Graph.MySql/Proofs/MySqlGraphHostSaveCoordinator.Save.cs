namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed class SaveUnit
        : IMySqlGraphMutationUnit<int>, IMySqlGraphHostSaveUnit
    {
        private readonly Dictionary<GraphModelDescriptor, GraphBinding> _bindings;
        private readonly List<MySqlGraphFeatureProtection.DomainResolution> _domainResolutions;
        private readonly Dictionary<GraphHostMutationPlan.EntrySnapshot, Effect> _effectByEntry;
        private readonly List<Effect> _effects;
        private readonly List<Excluded> _excluded;
        private readonly List<Observation> _observations;
        private readonly List<MySqlGraphHostDomainProtection.OwnerAbsence> _ownerAbsences;
        private readonly GraphHostMutationPlan _plan;
        private readonly List<GraphHostMutationPlan.DomainSnapshot> _resolvedInputs;
        private readonly Func<CancellationToken, Task<int>> _saveChanges;
        private MySqlGraphAdjacencyHostSave? _adjacency;
        private GraphHostProofSaveAttempt? _attempt;
        private MySqlGraphHostProofAuthority? _authority;
        private bool _disposed;
        private MySqlGraphNativeProofGuard? _guard;
        private NativeSaveOwner? _owner;
        private MySqlGraphHostProofAuthority.Participation? _participation;
        private bool _participationBound;
        private bool _proofProtected;
        private long _reservedResolved;
        private MySqlGraphRuntimeFacts? _runtime;
        private MySqlGraphMutationScope? _scope;
        private GraphHostProofScopeState? _state;

        public SaveUnit(
            GraphHostMutationPlan plan,
            Func<CancellationToken, Task<int>> saveChanges
        )
        {
            _plan = plan;
            _saveChanges = saveChanges;
            _bindings = new Dictionary<GraphModelDescriptor, GraphBinding>(ReferenceEqualityComparer.Instance);
            _observations = [];
            _effects = [];
            _ownerAbsences = [];
            _excluded = [];
            _domainResolutions = [];
            _resolvedInputs = [];
            _effectByEntry =
                new Dictionary<GraphHostMutationPlan.EntrySnapshot, Effect>(ReferenceEqualityComparer.Instance);
        }

        public bool HasSelectedWrites => _plan.HasSelectedWrites;

        /// <inheritdoc />
        public GraphBinding Binding => field ??= _plan.HasSelectedWrites
            ? Bind(
                _plan.Domains.Count != 0
                    ? _plan.Domains[0].Binding.Definition
                    : _plan
                        .Entries
                        .SelectMany(entry => entry.AdjacencyBindings)
                        .First()
                        .Definition)
            : FindGroup(_plan.Rental.Context)
                ?.Scope.Binding
            ?? throw new InvalidOperationException("An unselected borrowed save requires its real active frame.");

        /// <inheritdoc />
        public GraphExecutionScope Execution => _plan.Execution;

        /// <inheritdoc />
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
                    try
                    {
                        RetainResolved(2);
                        _ownerAbsences.Add(absence);
                        _excluded.Add(new Excluded(effect, input.Binding));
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
            await _adjacency
                .PrepareEnvelopesAsync(protectedGuard, cancellationToken)
                .ConfigureAwait(false);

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

        /// <inheritdoc />
        public ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            var attempt = _attempt;
            _attempt = null;
            Exception? failure = null;

            if (attempt is not null)
            {
                try
                {
                    _state!.Release(attempt);
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);

                    try
                    {
                        attempt.Dispose();
                    }
                    catch (Exception additional)
                    {
                        Append(additional);
                    }
                }
            }

            try
            {
                _owner?.EndEfChild();
            }
            catch (Exception cleanup)
            {
                Append(cleanup);
            }

            if (_participation is { } participation)
            {
                _participation = null;

                try
                {
                    if (_participationBound)
                    {
                        _participationBound = false;
                        _state!.ReleaseNativeParticipation(participation);
                    }
                    else
                    {
                        participation.Dispose();
                    }
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);

                    try
                    {
                        participation.Dispose();
                    }
                    catch (Exception additional)
                    {
                        Append(additional);
                    }
                }
            }

            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;

            void Append(
                Exception cleanup
            )
            {
                var boundary = _scope!.Boundary;

                if (boundary.PrimaryFailure is not null)
                {
                    boundary.RecordCleanup(cleanup);
                }
                else
                {
                    failure = cleanup;
                    boundary.RecordPrimary(cleanup);
                }
            }
        }

        /// <inheritdoc />
        public async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(scope, boundary, witness, runtime))
            {
                return MySqlGraphMutationReconciliation.NativeHostAborted;
            }

            var proof = _proofProtected && _guard is { } guard
                ? await guard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false)
                : MySqlGraphMutationReconciliation.NoTouchedState;

            var adjacency = _adjacency?.ReconcileRollback() ?? true;

            if (proof is MySqlGraphMutationReconciliation.NativeHostAborted)
            {
                return proof;
            }

            if (!witness.Active
                || witness.AddressFailure is not null
                || !adjacency
                || proof is MySqlGraphMutationReconciliation.Unverified)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            return boundary.EffectsMayHaveDispatched
                ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                : MySqlGraphMutationReconciliation.NoTouchedState;
        }

        /// <inheritdoc />
        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (_proofProtected)
            {
                _guard!.Complete(scope);
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            Exception? failure = null;
            Dispose(_adjacency);
            _adjacency = null;
            Dispose(_guard);
            _guard = null;

            for (var index = _effects.Count - 1; index >= 0; index--)
            {
                Dispose(_effects[index]);
            }

            for (var index = _ownerAbsences.Count - 1; index >= 0; index--)
            {
                Dispose(_ownerAbsences[index]);
            }

            _ownerAbsences.Clear();
            _excluded.Clear();

            for (var index = _domainResolutions.Count - 1; index >= 0; index--)
            {
                Dispose(_domainResolutions[index]);
            }

            _domainResolutions.Clear();
            _resolvedInputs.Clear();

            if (_reservedResolved != 0)
            {
                var reserved = _reservedResolved;
                _reservedResolved = 0;
                failure = MySqlGraphMutationCleanup.Release(_scope!.Boundary, Execution, reserved, failure);
            }

            if (_participation is { } participation)
            {
                _participation = null;

                try
                {
                    if (_participationBound)
                    {
                        _participationBound = false;
                        _state!.ReleaseNativeParticipation(participation);
                    }
                    else
                    {
                        participation.Dispose();
                    }
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);

                    try
                    {
                        // WHY: A revoked/replaced scoped slot cannot retain this operation's
                        // otherwise untransferred native membership. Disposal is identity-safe.
                        participation.Dispose();
                    }
                    catch (Exception additional)
                    {
                        Append(additional);
                    }
                }
            }

            Dispose(_plan);
            _observations.Clear();
            _effects.Clear();
            _effectByEntry.Clear();
            _bindings.Clear();
            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;

            void Dispose(
                IDisposable? resource
            )
            {
                try
                {
                    resource?.Dispose();
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);
                }
            }

            void Append(
                Exception cleanup
            )
            {
                _authority?.Retire();

                if (_scope?.Boundary.PrimaryFailure is not null)
                {
                    _scope.Boundary.RecordCleanup(cleanup);
                }
                else if (failure is null)
                {
                    failure = cleanup;
                    _scope?.Boundary.RecordPrimary(cleanup);
                }
                else
                {
                    _scope!.Boundary.RecordCleanup(cleanup);
                }
            }
        }

        /// <summary>Binds the actual native frame and requires its qualified rollback marker before IO.</summary>
        private void PrepareNativeFrame(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            _scope = scope;
            _plan.Validate();
            scope.Validate(cancellationToken);

            if (!_plan.Index.IsEmpty)
            {
                GraphHostProofServiceRegistration.ValidateFinalTopology(_plan.Rental.Context);
            }

            var needsProof = !GraphModelMapping.GetHostProofIndex(_plan.Rental.Context.Model)
                .IsEmpty;

            if (needsProof || scope.NativeFrame is not null)
            {
                _guard = new MySqlGraphNativeProofGuard(scope);
                _authority = _guard.Authority;
            }

            if (scope.Boundary.SupportsSavepoints is not true)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.IncompatibleReadView,
                    "This coordinated Host-save profile requires its qualified whole-unit rollback marker.");
            }

            // WHY: Every save runs inside the actual outer composition's closed envelope.
            // Borrow its exact instances for the frozen plan before parent/absence reads;
            // equivalent newly created bindings cannot replace that frame's native owners.
            CaptureBindings();
            scope.BindHostDefinitions(_bindings.Values.ToArray());
        }

        /// <summary>Captures each affected entry's distinct proof-domain footprint in declaration order.</summary>
        private Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphHostReadDomainBinding>>
            CaptureEffectFootprints()
        {
            var footprints = new Dictionary<GraphHostMutationPlan.EntrySnapshot,
                List<GraphHostReadDomainBinding>>(ReferenceEqualityComparer.Instance);

            // WHY: ExecuteAsync appends _plan.Domains entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Domains.Count; index++)
            {
                var input = _plan.Domains[index];

                if (!footprints.TryGetValue(input.Entry, out var selected))
                {
                    selected = [];
                    footprints.Add(input.Entry, selected);
                }

                if (!selected.Contains(input.Binding))
                {
                    selected.Add(input.Binding);
                }
            }

            return footprints;
        }

        /// <summary>Joins native participation and selects the already owned proof protection authority.</summary>
        private (GraphHostProofScopeState State, MySqlGraphNativeProofGuard? Guard) JoinProofProtection(
            MySqlGraphMutationScope scope,
            int protectedRequestCount
        )
        {
            _state = _plan.Rental.Context.GetService<GraphHostProofScopeState>();

            if (_authority is { } authority)
            {
                _participation = authority.Join(scope.Lease, _plan.Rental);
                _state.BindNativeParticipation(_participation);
                _participationBound = true;
            }

            _proofProtected = protectedRequestCount != 0
                || _domainResolutions.Count != 0
                || _ownerAbsences.Count != 0;

            var protectedGuard = _proofProtected
                ? _guard ?? throw Invariant("Selected proof requests lost their native guard.")
                : null;

            return (_state, protectedGuard);
        }

        /// <summary>Validates all retained missing-owner exclusions against their captured effects.</summary>
        private void ValidateExcludedEffects()
        {
            // WHY: Validate each excluded effect against its captured binding before advancing the Host save.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _excluded.Count; index++)
            {
                _excluded[index]
                    .Effect
                    .ValidateExcluded(_excluded[index].Binding);
            }
        }

        /// <summary>Selects only proof observations whose actual persisted effect requires a version advance.</summary>
        private List<MySqlGraphNativeProofGuard.Observation> AdvancingObservations()
        {
            List<MySqlGraphNativeProofGuard.Observation> advancing = [];

            // WHY: ExecuteAsync appends _observations entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < _observations.Count; index++)
            {
                var observation = _observations[index];

                if (_effectByEntry[observation.Input.Entry]
                    .RequiresAdvance(observation.Input.Binding))
                {
                    advancing.Add(observation.Proof);
                }
            }

            return advancing;
        }

        private void RetainResolved(
            long count
        )
        {
            Execution.Retain(count);
            _reservedResolved = checked(_reservedResolved + count);
        }

        private void AddResolvedRequest(
            List<MySqlGraphHostDomainProtection.DomainRequest> requests,
            GraphHostMutationPlan.DomainSnapshot input,
            GraphBinding binding,
            GraphInstanceKey key,
            IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses
        )
        {
            RetainResolved(2);
            requests.Add(
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    input.Binding.Proof,
                    key,
                    addresses));

            _resolvedInputs.Add(input);
        }

        private GraphBinding Bind(
            GraphModelDescriptor definition
        )
        {
            if (!_bindings.TryGetValue(definition, out var binding))
            {
                binding = _scope is { } scope
                    ? scope.ResolveHostBinding(definition)
                    : FindGroup(_plan.Rental.Context)
                        ?.Scope
                        .ResolveHostBinding(definition)
                    ?? GraphBinding.Create(_plan.Rental.Context, definition.AccessType);

                _bindings.Add(definition, binding);
            }

            return binding;
        }

        private void CaptureBindings()
        {
            // WHY: Capture bindings from plan domains before adding bindings selected by individual entries.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Domains.Count; index++)
            {
                _ = Bind(_plan.Domains[index].Binding.Definition);
            }

            // WHY: Visit planned entries in save order while collecting their closed Host binding envelope.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _plan.Entries.Count; index++)
            {
                var selected = _plan.Entries[index].AdjacencyBindings;

                // WHY: Append each entry's selected binding in captured order to the closed Host envelope.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var bindingIndex = 0; bindingIndex < selected.Count; bindingIndex++)
                {
                    _ = Bind(selected[bindingIndex].Definition);
                }
            }
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private static MySqlGraphHostDomainProtection.SourceAddress[] Addresses(
            GraphHostMutationPlan.DomainSnapshot domain
        )
        {
            if (!domain.IsOriginal
                || domain.Binding.Source is not { } source
                || (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
                    && !GraphSourceScope.IsAuxiliary(source.Kind)))
            {
                return [];
            }

            var locator = MySqlGraphSourceQuery.Locator(source);
            var values = new object?[locator.Count];

            for (var index = 0; index < values.Length; index++)
            {
                var property = locator[index];
                var actual = domain.Binding.Properties.GetValueOrDefault(property, property);
                values[index] = domain.Entry.Value(actual, original: true);
            }

            return [new MySqlGraphHostDomainProtection.SourceAddress(source, values)];
        }

        private sealed record Excluded(
            Effect Effect,
            GraphHostReadDomainBinding Binding
        );

        private sealed record Observation(
            GraphHostMutationPlan.DomainSnapshot Input,
            MySqlGraphNativeProofGuard.Observation Proof
        );
    }
}
