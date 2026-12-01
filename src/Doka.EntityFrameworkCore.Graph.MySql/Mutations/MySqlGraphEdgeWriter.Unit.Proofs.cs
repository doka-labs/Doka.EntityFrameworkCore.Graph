namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    internal abstract partial class Unit<TGraphKey, TResult>
    {
        /// <summary>
        /// Closes selected source/dependency ranges and their immutable baseline before any WP source read.
        /// </summary>
        protected async Task ProtectSourceClosureAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            if (Binding.Descriptor.HostReadProofs.Count == 0)
            {
                return;
            }

            var requests = new MySqlGraphHostDomainProtection.DomainRequest[Binding.Descriptor.HostReadProofs.Count];

            for (var index = 0; index < requests.Length; index++)
            {
                var proof = Binding.Descriptor.HostReadProofs[index];

                // WHY: This acquires real range/header protection, not row membership. WP's
                // sealed SourceRead observes its actual finite rows against this same baseline.
                requests[index] = new MySqlGraphHostDomainProtection.DomainRequest(
                    Binding,
                    proof,
                    OperationBinding.GraphInstance,
                    []);
            }

            SourceGuard = new MySqlGraphNativeProofGuard(scope);
            await SourceGuard
                .ProtectAsync(requests, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Requires an actual local marker before the first effect in this native reference profile.</summary>
        protected static void RequireAtomicEffects(
            MySqlGraphMutationScope scope
        )
        {
            if (!scope.Boundary.HasQualifiedRollbackMarker)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.IncompatibleReadView,
                    "This native writer profile requires its actual qualified local rollback marker before effects.");
            }
        }

        /// <summary>
        /// Verifies the exact before-qualified affected proofs, or an actual no-op's unchanged predecessor.
        /// </summary>
        protected Task VerifyProofsAsync(
            IReadOnlyList<MySqlGraphNativeProofGuard.Observation>? advancing,
            CancellationToken cancellationToken
        )
        {
            if (SourceGuard is null)
            {
                return Task.CompletedTask;
            }

            if (advancing is null)
            {
                return SourceGuard.VerifyUnchangedAsync(cancellationToken);
            }

            return SourceGuard.VerifyAndAdvanceAsync(advancing, cancellationToken);
        }

        /// <summary>Checks the group's outer instance precondition before any child may change its token.</summary>
        protected async Task RequireGroupVersionAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var instance = OperationBinding.VersionPreconditions
                .FirstOrDefault(state => state.Role is GraphVersionRole.Instance);

            if (instance is null)
            {
                return;
            }

            var protection = Protection ?? throw Invalid("An atomic group has no actual version protection.");
            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding
                        .WithoutVersion()
                        .WithVersion(instance),
                    GraphVersionRole.Instance,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Correlates exact native owners before lifecycle deletion can remove their rows.</summary>
        protected async Task PrepareRetiredProofsAsync(
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows,
            CancellationToken cancellationToken
        )
        {
            if (rows.Count == 0)
            {
                return;
            }

            var protection = Protection ?? throw Invalid("Lifecycle retirement has no actual protection owner.");
            _retirementAdmission = protection.Frame.AdmitLifecycleRetirements(protection, rows);

            if (SourceGuard is not null)
            {
                await SourceGuard
                    .PrepareRetirementsAsync(rows, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>Verifies actual retired owners and the successors of every surviving affected proof.</summary>
        protected Task VerifyRetiredProofsAsync(
            IReadOnlyList<MySqlGraphNativeProofGuard.Observation> advancing,
            CancellationToken cancellationToken
        ) => SourceGuard?.VerifyAndRetireAsync(advancing, cancellationToken) ?? Task.CompletedTask;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Qualifies every actual model-wide affected domain before the first mutation effect.</summary>
        protected async ValueTask<IReadOnlyList<MySqlGraphNativeProofGuard.Observation>> RequireAffectedAsync<TState>(
            GraphSourceDescriptor source,
            TState state,
            Func<TState, IProperty, object?> read,
            CancellationToken cancellationToken
        )
        {
            var selection = GraphModelMapping
                .GetHostProofIndex(Binding.Context.Model)
                .Find(source.Metadata);

            if (selection is null
                || selection.DomainBindings.Count == 0)
            {
                return [];
            }

            var guard = SourceGuard ?? throw UnprotectedDomain();
            var protection = Protection ?? throw Invalid("The original has no actual before-protection owner.");
            List<MySqlGraphNativeProofGuard.Observation> affected = [];
            var seen = new HashSet<MySqlGraphNativeProofGuard.Observation>(ReferenceEqualityComparer.Instance);

            // WHY: RequireAffectedAsync walks selection.DomainBindings in stored order, completing each native
            // operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selection.DomainBindings.Count; index++)
            {
                var binding = selection.DomainBindings[index];
                var components = binding.ProjectComponents(state, read);
                var key = GraphInstanceKey.FromTracked(
                    binding.Dependency.DomainKey.CanonicalType,
                    MySqlGraphProjection.Compose(binding.Dependency.DomainKey, components));

                var matched = false;

                // WHY: RequireAffectedAsync walks guard.Observations in stored order, completing each native
                // operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var observationIndex = 0; observationIndex < guard.Observations.Count; observationIndex++)
                {
                    var observation = guard.Observations[observationIndex];

                    if (!ReferenceEquals(observation.Request.Binding.Descriptor, binding.Definition)
                        || !ReferenceEquals(observation.Request.Proof, binding.Proof))
                    {
                        continue;
                    }

                    var requested = MySqlGraphHostProofStore.Bind(observation.Request.Binding, binding.Proof, key);

                    if (!await requested
                            .Version
                            .ContainsOwnerAsync(
                                protection.Frame,
                                observation.Progress.VersionOwner,
                                cancellationToken)
                            .ConfigureAwait(false)
                        || !await requested
                            .Incarnation
                            .ContainsOwnerAsync(
                                protection.Frame,
                                observation.Progress.IncarnationOwner,
                                cancellationToken)
                            .ConfigureAwait(false))
                    {
                        continue;
                    }

                    matched = true;

                    if (seen.Add(observation))
                    {
                        affected.Add(observation);
                    }
                }

                if (!matched)
                {
                    // WHY: A nonmatch can identify another affected domain. It is not evidence
                    // that the write is irrelevant, and a postinsert baseline would be too late.
                    throw UnprotectedDomain();
                }
            }

            return affected;
        }
    }
}
