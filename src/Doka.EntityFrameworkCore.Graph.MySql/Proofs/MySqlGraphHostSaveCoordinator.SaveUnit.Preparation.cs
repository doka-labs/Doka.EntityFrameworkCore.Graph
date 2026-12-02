namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed partial class SaveUnit
    {
        /// <summary>Retires the authority and records the cleanup as primary only when none exists yet.</summary>
        private Exception? Appended(
            Exception cleanup,
            Exception? failure
        )
        {
            _authority?.Retire();

            if (_scope?.Boundary.PrimaryFailure is not null)
            {
                _scope.Boundary.RecordCleanup(cleanup);
            }
            else if (failure is null)
            {
                _scope?.Boundary.RecordPrimary(cleanup);

                return cleanup;
            }
            else
            {
                _scope!.Boundary.RecordCleanup(cleanup);
            }

            return failure;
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
    }
}
