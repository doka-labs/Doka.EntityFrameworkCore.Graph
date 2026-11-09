namespace Doka.EntityFrameworkCore.Graph.MySql;

internal interface IMySqlGraphHostSaveUnit
{
    bool HasSelectedWrites { get; }
}

/// <summary>Coordinates one explicit Host save through real native domain protection and the shared boundary.</summary>
internal sealed class MySqlGraphHostSaveCoordinator : GraphHostSaveCoordinator
{
    private bool _executing;

    internal override GraphExecutionScope? BorrowExecution(
        DbContext context
    ) => FindGroup(context)
        ?.Execution;

    /// <inheritdoc />
    internal override Task<int> ExecuteAsync(
        DbContext context,
        GraphExecutionScope execution,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {
        if (_executing)
        {
            throw GraphHostProofSavePlan.Invalid("Await the existing coordinated Host save before starting another.");
        }

        _executing = true;
        GraphHostMutationPlan? plan = null;
        var group = FindGroup(context);
        execution = group?.Execution ?? execution;

        try
        {
            plan = GraphHostMutationPlan.Create(
                context,
                execution,
                group is { CaptureDirect: true }
                    ? group.Scope.Binding.Descriptor
                    : null);

            Exception? preparationFailure = null;

            try
            {
                plan.CaptureEntries();
            }
            catch (Exception primary)
            {
                // WHY: A partially captured plan already owns charged snapshots. Its failure enters
                // the same runner before Open, rather than escaping a second cleanup/publication path.
                preparationFailure = primary;
            }

            if (preparationFailure is null
                && !plan.HasSelectedWrites
                && group is null)
            {
                plan.Dispose();
                _executing = false;

                return saveChanges(cancellationToken);
            }

            if (group is not null
                && plan is { HasSelectedWrites: false, Index.IsEmpty: true })
            {
                plan.Dispose();

                return ExecuteUnselectedAsync(group, saveChanges, preparationFailure, cancellationToken);
            }

            var unit = new SaveUnit(plan, saveChanges);

            return ExecuteUnitAsync(unit, group, preparationFailure, cancellationToken);
        }
        catch
        {
            _executing = false;
            plan?.Dispose();

            throw;
        }
    }

    private async Task<int> ExecuteUnselectedAsync(
        MySqlGraphMutationGroup group,
        Func<CancellationToken, Task<int>> saveChanges,
        Exception? preparationFailure,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await group
                .ExecuteChildAsync(
                    new UnselectedSaveUnit(group, saveChanges),
                    cancellationToken,
                    preparationFailure,
                    hostSave: true)
                .ConfigureAwait(false);
        }
        finally
        {
            _executing = false;
        }
    }

    internal static MySqlGraphMutationGroup? FindGroup(
        DbContext context
    ) => ((IInfrastructure<IServiceProvider>)context)
        .Instance
        .GetServices<GraphMutationExecutor>()
        .OfType<MySqlGraphMutationExecutor>()
        .SingleOrDefault()
        ?.ActiveGroup;

    /// <summary>Runs the explicit Host callback while its actual outer frame remains the save owner.</summary>
    internal static async Task ExecuteHostCallbackAsync(
        MySqlGraphMutationScope scope,
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        var group = FindGroup(scope.Lease.Context)
            ?? throw new InvalidOperationException("The Host callback requires its actual outer mutation owner.");

        if (!ReferenceEquals(group.Scope, scope))
        {
            throw new InvalidOperationException("The Host callback belongs to another native mutation frame.");
        }

        scope.Validate(cancellationToken);
        await hostChange(cancellationToken)
            .ConfigureAwait(false);

        group.ThrowIfFailed();
        scope.Validate(cancellationToken);
    }

    private async Task<int> ExecuteUnitAsync(
        SaveUnit unit,
        MySqlGraphMutationGroup? group,
        Exception? preparationFailure,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return group is not null
                ? await group
                    .ExecuteChildAsync(unit, cancellationToken, preparationFailure, hostSave: true)
                    .ConfigureAwait(false)
                : await MySqlGraphMutationBoundaryRunner
                    .RunAsync(unit, cancellationToken, preparationFailure)
                    .ConfigureAwait(false);
        }
        finally
        {
            _executing = false;
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Lends a native command child when the immutable model selects no graph proof footprint.</summary>
    private sealed class UnselectedSaveUnit : IMySqlGraphMutationUnit<int>, IMySqlGraphHostSaveUnit
    {
        private readonly MySqlGraphMutationGroup _group;
        private readonly Func<CancellationToken, Task<int>> _saveChanges;

        private MySqlGraphRuntimeFacts? _runtime;

        public UnselectedSaveUnit(
            MySqlGraphMutationGroup group,
            Func<CancellationToken, Task<int>> saveChanges
        )
        {
            _group = group;
            _saveChanges = saveChanges;
        }

        public bool HasSelectedWrites => false;
        public GraphBinding Binding => _group.Scope.Binding;
        public GraphExecutionScope Execution => _group.Execution;

        public async ValueTask<int> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !GraphModelMapping.GetHostProofIndex(Binding.Context.Model)
                    .IsEmpty)
            {
                throw new InvalidOperationException("The unselected native save lost its exact empty model footprint.");
            }

            scope.Validate(cancellationToken);
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            scope.Boundary.RecordPossibleEffect();
            using var loan = scope.Lease.ObserveEfQueryExecution();
            var result = await _saveChanges(cancellationToken)
                .ConfigureAwait(false);

            scope.Validate(cancellationToken);

            return result;
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        public ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        )
        {
            // WHY: This unselected unit only interprets the cleanup witness; other contract branches perform IO.

            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(
                    scope,
                    boundary,
                    witness,
                    runtime))
            {
                return ValueTask.FromResult(MySqlGraphMutationReconciliation.NativeHostAborted);
            }

            var restored = ReferenceEquals(scope, _group.Scope)
                && witness is { Active: true, AddressFailure: null }
                && boundary is
                {
                    HasQualifiedRollbackMarker: true,
                    MarkerRolledBack: true,
                    MarkerReleased: true,
                    FinalIdentityVerified: true,
                    CleanupFailures.Count: 0,
                };

            return ValueTask.FromResult(
                restored
                    ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                    : MySqlGraphMutationReconciliation.Unverified);
        }

        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !scope.Boundary.CompletionValidated)
            {
                throw new InvalidOperationException("The unselected native save has not completed its actual frame.");
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Owns only this save's actual plan, protection, attempt and provisional native journal.</summary>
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
        private GraphBinding? _binding;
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
        public GraphBinding Binding => _binding ??= _plan.HasSelectedWrites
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
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_guard is { } preparedGuard)
            {
                await preparedGuard
                    .PrepareNativeAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            var requests = new List<MySqlGraphHostDomainProtection.DomainRequest>();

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
                            input,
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

                    for (var domainIndex = 0; domainIndex < resolution.Domains.Count; domainIndex++)
                    {
                        AddResolvedRequest(requests, domain, binding, resolution.Domains[domainIndex], addresses);
                    }
                }
                else
                {
                    AddResolvedRequest(requests, domain, binding, input, addresses);
                }
            }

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

            _state = _plan.Rental.Context.GetService<GraphHostProofScopeState>();

            if (_authority is { } authority)
            {
                _participation = authority.Join(scope.Lease, _plan.Rental);
                _state.BindNativeParticipation(_participation);
                _participationBound = true;
            }

            _proofProtected = protectedRequests.Count != 0
                || _domainResolutions.Count != 0
                || _ownerAbsences.Count != 0;

            var protectedGuard = _proofProtected
                ? _guard ?? throw Invariant("Selected proof requests lost their native guard.")
                : null;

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
            _state.Install(_attempt);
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

            // WHY: Validate each excluded effect against its captured binding before advancing the Host save.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _excluded.Count; index++)
            {
                _excluded[index]
                    .Effect
                    .ValidateExcluded(_excluded[index].Binding);
            }

            await _adjacency
                .ValidateFeaturesAsync(_attempt, cancellationToken)
                .ConfigureAwait(false);

            var advancing = new List<MySqlGraphNativeProofGuard.Observation>();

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
            object key,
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

        private static MySqlGraphHostDomainProtection.SourceAddress[] Addresses(
            GraphHostMutationPlan.DomainSnapshot domain
        )
        {
            if (!domain.IsOriginal
                || domain.Binding.Source is not { } source
                || (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
                    && !GraphSourceScope.IsAuxiliary(source.Kind)))
            {
                return Array.Empty<MySqlGraphHostDomainProtection.SourceAddress>();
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

    /// <summary>Lends exactly one native EF child; lifecycle and proof meaning remain with their owners.</summary>
    private sealed class NativeSaveOwner
        : GraphHostProofSaveOwner
    {
        private readonly MySqlGraphAdjacencyHostSave _adjacency;
        private readonly MySqlGraphNativeProofGuard? _guard;
        private readonly MySqlGraphHostProofAuthority.Participation? _participation;
        private readonly GraphContextRental _rental;
        private readonly MySqlGraphMutationScope _scope;
        private IDisposable? _commandObservation;

        private MySqlGraphHostProofAuthority.EfLoan? _loan;

        public NativeSaveOwner(
            MySqlGraphMutationScope scope,
            GraphContextRental rental,
            MySqlGraphHostProofAuthority.Participation? participation,
            MySqlGraphNativeProofGuard? guard,
            MySqlGraphAdjacencyHostSave adjacency
        )
        {
            _scope = scope;
            _rental = rental;
            _participation = participation;
            _guard = guard;
            _adjacency = adjacency;
        }

        internal override void ValidateFrame(
            GraphContextRental actualRental,
            GraphExecutionScope execution,
            IRelationalConnection connection
        )
        {
            // WHY: Rental is a value capture. Both full lease stamps must still validate;
            // comparing their live context references then identifies the same borrowed rental.
            _rental.Validate();
            actualRental.Validate();

            if (!ReferenceEquals(_rental.Context, actualRental.Context)
                || !ReferenceEquals(_scope.Execution, execution)
                || !ReferenceEquals(_scope.Lease.Connection, connection))
            {
                throw GraphHostProofSavePlan.Invalid("The Host save does not borrow this exact protected frame.");
            }

            _scope.Validate(execution.CancellationToken);
            _guard?.Validate();
            _adjacency.Validate();
            _participation?.Validate();
        }

        internal override void BeginEfChild()
        {
            if (_participation is null)
            {
                _commandObservation = _scope.Lease.ObserveEfQueryExecution();

                return;
            }

            var loan = _scope.NativeFrame!.BeginEfChild(_participation);
            _loan = loan;

            try
            {
                var logger = _scope.Lease.Context.GetService<IRelationalCommandDiagnosticsLogger>()
                        as MySqlGraphHostProofCommandDiagnostics
                    ?? throw GraphHostProofSavePlan.Invalid("The actual native Host command observer was replaced.");

                _commandObservation = logger.ObserveEfCommands(_scope.Lease);
            }
            catch
            {
                _loan = null;

                try
                {
                    loan.Dispose();
                }
                catch (Exception cleanup)
                {
                    _scope.Boundary.RecordCleanup(cleanup);
                }

                throw;
            }
        }

        internal override void EndEfChild()
        {
            var loan = _loan;
            _loan = null;
            var observation = _commandObservation;
            _commandObservation = null;
            Exception? failure = null;
            Dispose(observation);
            Dispose(loan);
            GraphReadCleanup.Throw(failure);

            return;

            void Dispose(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    if (_scope.Boundary.PrimaryFailure is not null)
                    {
                        _scope.Boundary.RecordCleanup(cleanup);
                    }
                    else
                    {
                        failure = cleanup;
                        _scope.Boundary.RecordPrimary(cleanup);
                    }
                }
            }
        }

        internal override void RecordPrimary(
            Exception primary
        ) => _scope.Boundary.RecordPrimary(primary);

        internal override void RecordCleanup(
            Exception cleanup
        ) => _scope.Boundary.RecordCleanup(cleanup);
    }

    /// <summary>Verifies frozen selected effects and actual native subtype populations on one physical row.</summary>
    private sealed class Effect : IDisposable
    {
        private readonly IReadOnlyList<GraphHostReadDomainBinding> _bindings;
        private readonly Intrinsic?[] _intrinsic;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly Dictionary<IProperty, int> _positions;
        private readonly IProperty[] _projection;
        private readonly bool[] _requiresAdvance;
        private readonly long _reserved;
        private readonly MySqlGraphMutationScope _scope;
        private readonly MySqlGraphMutationTable _table;
        private NativeRow? _after;
        private NativeRow? _before;
        private bool _disposed;
        private bool _verified;

        internal Effect(
            GraphHostMutationPlan.EntrySnapshot entry,
            MySqlGraphMutationScope scope,
            IReadOnlyList<GraphHostReadDomainBinding> bindings
        )
        {
            Entry = entry;
            _scope = scope;
            _bindings = bindings;
            MySqlGraphWriterSourceQuery.ValidatePhysicalShape(entry.EntityType);
            _table = new MySqlGraphMutationTable(
                entry.EntityType,
                scope.Lease.Context.GetService<ISqlGenerationHelper>());

            _locator = entry.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("A selected Host effect has no complete actual physical locator.");

            _reserved = checked((long)_locator.Count + entry.Properties.Count + 2L * bindings.Count);
            scope.Execution.Retain(_reserved);

            try
            {
                _projection = _locator
                    .Concat(entry.Properties.Where(entry.IsWritten))
                    .Distinct()
                    .ToArray();

                _positions = _projection
                    .Select((property, position) => (property, position))
                    .ToDictionary(pair => pair.property, pair => pair.position);

                _intrinsic = new Intrinsic?[bindings.Count];
                _requiresAdvance = new bool[bindings.Count];

                for (var index = 0; index < bindings.Count; index++)
                {
                    var declared = bindings[index].Source?.Metadata ?? bindings[index].Dependency.Metadata;

                    // WHY: True shared-row aliases have different EF roots and retain their
                    // obligation. Only intrinsic same-hierarchy populations can be excluded here.
                    if (ReferenceEquals(declared.GetRootType(), entry.EntityType.GetRootType())
                        && entry.EntityType.FindDiscriminatorProperty() is { } column
                        && declared.FindDiscriminatorProperty() is { } expected)
                    {
                        _intrinsic[index] = new Intrinsic(
                            column,
                            expected,
                            declared
                                .GetDerivedTypesInclusive()
                                .Where(type => !type.ClrType.IsAbstract)
                                .Select(type =>
                                    MySqlGraphProjection.Snapshot(expected, type.GetDiscriminatorValue()))
                                .ToArray());
                    }
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        scope.Boundary,
                        scope.Execution,
                        _reserved,
                        primary));

                throw;
            }
        }

        internal GraphHostMutationPlan.EntrySnapshot Entry { get; }

        /// <summary>Gets whether actual subtype exclusion must precede proof-owner classification.</summary>
        internal bool RequiresEarlyBefore => _intrinsic.Any(value => value is not null);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;
            DisposeOwner(_after);
            DisposeOwner(_before);
            failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, _reserved, failure);
            GraphReadCleanup.Throw(failure);

            return;

            void DisposeOwner(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_scope.Boundary, failure, cleanup);
                }
            }
        }

        internal bool RequiresAdvance(
            GraphHostReadDomainBinding binding
        )
        {
            RequireVerified();

            return _requiresAdvance[Position(binding)];
        }

        /// <summary>Allows only a genuine before-inapplicable intrinsic candidate to borrow owner absence.</summary>
        internal bool CanExcludeMissingOwner(
            GraphHostReadDomainBinding binding
        )
        {
            var index = Position(binding);
            var before = _before ?? throw Invariant("The native before population has not been observed.");
            before.RequireCurrent();

            return _intrinsic[index] is not null
                && !before.Applies(index)
                && !_locator.Any(Entry.IsUnknown);
        }

        /// <summary>Rejects an actual after population whose proof owner was genuinely absent before saving.</summary>
        internal void ValidateExcluded(
            GraphHostReadDomainBinding binding
        )
        {
            RequireVerified();

            if (!CanExcludeMissingOwner(binding)
                || _after!.Applies(Position(binding)))
            {
                throw Invariant("The actual Host effect entered a subtype whose required proof owner is absent.");
            }
        }

        internal async ValueTask ObserveBeforeAsync(
            CancellationToken cancellationToken
        )
        {
            if (_before is not null)
            {
                throw Invariant("The actual native before population cannot be replaced.");
            }

            var comparisons = new List<MySqlGraphNativeProtectionRead.Comparison>();
            var types = AddIntrinsic(comparisons);
            _before = await ReadAsync(
                    Address(null, original: true),
                    _projection,
                    comparisons,
                    types,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        internal async ValueTask VerifyAfterAsync(
            GraphHostProofSaveAttempt attempt,
            CancellationToken cancellationToken
        )
        {
            var before = _before ?? throw Invariant("The actual native before population is missing.");
            before.RequireCurrent();
            var removed = Entry.State is EntityState.Deleted;
            var comparisons = new List<MySqlGraphNativeProtectionRead.Comparison>();
            var expected = removed
                ? default
                : AddValues(Values(attempt), comparisons);

            var unchanged = new Group[_bindings.Count];

            if (before.Exists
                && Entry.State is EntityState.Modified)
            {
                for (var index = 0; index < _bindings.Count; index++)
                {
                    var values = new Dictionary<IProperty, object?>();
                    var properties = _bindings[index].SelectedWriteProperties;

                    // WHY: VerifyAfterAsync appends properties entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var position = 0; position < properties.Count; position++)
                    {
                        var property = properties[position];

                        if (Entry.IsWritten(property))
                        {
                            values.Add(property, before.Value(_positions[property], property));
                        }
                    }

                    unchanged[index] = AddValues(values, comparisons);
                }
            }

            var types = AddIntrinsic(comparisons);
            _after = await ReadAsync(
                    Address(
                        removed
                            ? null
                            : attempt,
                        original: removed),
                    _locator,
                    comparisons,
                    types,
                    cancellationToken)
                .ConfigureAwait(false);

            if (removed
                ? _after.Exists
                : !_after.Exists || !_after.All(expected))
            {
                throw Invariant("The actual Host save did not persist its closed selected mapped effect.");
            }

            for (var index = 0; index < _bindings.Count; index++)
            {
                var changed = Entry.State switch
                {
                    EntityState.Added => _after.Exists,
                    EntityState.Deleted => before.Exists,
                    _ => !before.Exists || !_after.All(unchanged[index]),
                };

                _requiresAdvance[index] = changed && (before.Applies(index) || _after.Applies(index));
            }

            _verified = true;
        }

        private void RequireVerified()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_verified
                || _after is null)
            {
                throw Invariant("Actual selected effects and native after applicability have not been verified.");
            }

            _after.RequireCurrent();
        }

        private int Position(
            GraphHostReadDomainBinding binding
        )
        {
            for (var index = 0; index < _bindings.Count; index++)
            {
                if (ReferenceEquals(_bindings[index], binding))
                {
                    return index;
                }
            }

            throw Invariant("The population belongs to another actual selected write binding.");
        }

        private Group[] AddIntrinsic(
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons
        )
        {
            var result = new Group[_bindings.Count];

            for (var index = 0; index < result.Length; index++)
            {
                var start = comparisons.Count;

                if (_intrinsic[index] is { } intrinsic)
                {
                    for (var position = 0; position < intrinsic.Values.Count; position++)
                    {
                        comparisons.Add(
                            new MySqlGraphNativeProtectionRead.Comparison(
                                intrinsic.Column,
                                intrinsic.Expected,
                                intrinsic.Values[position]));
                    }
                }

                result[index] = new Group(start, comparisons.Count - start, _intrinsic[index] is null);
            }

            return result;
        }

        private static Group AddValues(
            IReadOnlyDictionary<IProperty, object?> values,
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons
        )
        {
            var start = comparisons.Count;

            foreach (var (property, value) in values)
            {
                comparisons.Add(new MySqlGraphNativeProtectionRead.Comparison(property, property, value));
            }

            return new Group(start, comparisons.Count - start);
        }

        private Dictionary<IProperty, object?> Address(
            GraphHostProofSaveAttempt? attempt,
            bool original
        )
        {
            var values = new Dictionary<IProperty, object?>(_locator.Count);

            // WHY: Address appends _locator entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _locator.Count; index++)
            {
                var property = _locator[index];
                values.Add(
                    property,
                    attempt is null
                        ? Entry.Value(property, original)
                        : Entry.FinalValue(property, attempt));
            }

            return values;
        }

        private Dictionary<IProperty, object?> Values(
            GraphHostProofSaveAttempt attempt
        )
        {
            var values = new Dictionary<IProperty, object?>();

            // WHY: Values appends Entry.Properties entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < Entry.Properties.Count; index++)
            {
                var property = Entry.Properties[index];

                if (Entry.IsWritten(property))
                {
                    values.Add(property, Entry.FinalValue(property, attempt));
                }
            }

            return values;
        }

        private async ValueTask<NativeRow> ReadAsync(
            IReadOnlyDictionary<IProperty, object?> address,
            IReadOnlyList<IProperty> projection,
            List<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            Group[] types,
            CancellationToken cancellationToken
        )
        {
            var reserved = checked((long)projection.Count + comparisons.Count + types.Length + 1);
            _scope.Execution.Retain(reserved);
            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;
            object?[]? values = null;
            bool[]? matches = null;
            NativeRow? result = null;

            try
            {
                var index = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        _scope,
                        _table,
                        _locator,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!StringComparer.Ordinal.Equals(index, "PRIMARY"))
                {
                    throw Invariant("The complete Host-effect locator requires its qualified native primary key.");
                }

                read = await MySqlGraphNativeProtectionRead
                    .OpenComparedAsync(
                        _scope,
                        _table,
                        projection,
                        address,
                        index,
                        MySqlGraphWriterLock.Share,
                        comparisons,
                        cancellationToken)
                    .ConfigureAwait(false);

                var native = read.RequireNativeReader();

                if (native.FieldCount != projection.Count + comparisons.Count)
                {
                    throw Invariant("The native Host-effect projection has an unexpected mapped shape.");
                }

                if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    _scope.Execution.AcquireTransition();
                    values = new object?[projection.Count];
                    matches = new bool[comparisons.Count];

                    for (var position = 0; position < values.Length; position++)
                    {
                        var property = projection[position];
                        values[position] = MySqlGraphProjection.Snapshot(
                            property,
                            MySqlGraphValueReader.Read(native, position, property.GetRelationalTypeMapping()));
                    }

                    for (var position = 0; position < matches.Length; position++)
                    {
                        matches[position] = native.GetBoolean(projection.Count + position);
                    }

                    if (await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A complete physical Host effect locator returned multiple rows.");
                    }
                }

                if (await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("The native Host-effect projection returned an additional result set.");
                }

                _scope.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_scope.Boundary, read, failure)
                .ConfigureAwait(false);

            if (failure is null)
            {
                try
                {
                    await (read ?? throw Invariant("The genuine native Host-effect reader is absent."))
                        .CompleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    _scope.Validate(cancellationToken);
                    result = new NativeRow(
                        _scope,
                        _table,
                        read,
                        values,
                        matches,
                        types,
                        reserved);
                }
                catch (Exception completion)
                {
                    failure = completion;
                }
            }

            if (failure is not null)
            {
                try
                {
                    read?.Abandon();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(_scope.Boundary, failure, cleanup);
                }

                failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, reserved, failure);
            }

            GraphReadCleanup.Throw(failure);

            return result ?? throw Invariant("The genuine native Host-effect result was not published.");
        }

        private sealed record Intrinsic(
            IProperty Column,
            IProperty Expected,
            IReadOnlyList<object?> Values
        );

        private readonly record struct Group(
            int Start,
            int Count,
            bool Unconditional = false
        );

        /// <summary>
        /// Publishes detached scalars only after genuine native reading, cleanup and table completion.
        /// </summary>
        private sealed class NativeRow
            : IDisposable
        {
            private readonly bool[]? _matches;
            private readonly MySqlGraphNativeProtectionRead _producer;
            private readonly long _reserved;
            private readonly MySqlGraphMutationScope _scope;
            private readonly MySqlGraphMutationTable _table;
            private readonly Group[] _types;
            private readonly object?[]? _values;

            private bool _disposed;

            public NativeRow(
                MySqlGraphMutationScope scope,
                MySqlGraphMutationTable table,
                MySqlGraphNativeProtectionRead producer,
                object?[]? values,
                bool[]? matches,
                Group[] types,
                long reserved
            )
            {
                _scope = scope;
                _table = table;
                _producer = producer;
                _values = values;
                _matches = matches;
                _types = types;
                _reserved = reserved;
            }

            internal bool Exists => _values is not null;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                if (_values is not null)
                {
                    Array.Clear(_values);
                }

                if (_matches is not null)
                {
                    Array.Clear(_matches);
                }

                Array.Clear(_types);
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        _scope.Boundary,
                        _scope.Execution,
                        _reserved,
                        null));
            }

            internal void RequireCurrent()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _producer.RequireCompletedTable(_scope, _table);
            }

            internal object? Value(
                int index,
                IProperty property
            )
            {
                RequireCurrent();

                return MySqlGraphProjection.Snapshot(
                    property,
                    (_values
                        ?? throw Invariant("An absent native row has no retained scalar values."))[index]);
            }

            internal bool Applies(
                int binding
            )
            {
                RequireCurrent();
                var group = _types[binding];

                if (!Exists)
                {
                    return false;
                }

                if (group.Unconditional)
                {
                    return true;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (_matches![index])
                    {
                        return true;
                    }
                }

                return false;
            }

            internal bool All(
                Group group
            )
            {
                RequireCurrent();

                if (!Exists)
                {
                    return false;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (!_matches![index])
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }
}
