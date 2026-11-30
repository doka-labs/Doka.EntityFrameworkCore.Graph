namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Writes authoritative originals while borrowing the shared protected native mutation boundary.</summary>
internal static partial class MySqlGraphEdgeWriter
{
    /// <summary>Inspects source shape only; current presence never chooses a hypothetical insertion owner.</summary>
    internal static GraphSupport Inspect<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool requireOriginalSource = true
    )
        where TGraphKey : notnull
    {
        var edges = 0;
        var sourceSupport = GraphSupport.Supported;

        try
        {
            // WHY: Inspect each declared edge source in definition order before selecting native mutation support.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
            {
                var source = binding.Descriptor.Sources[index];

                if (source.Kind is GraphSourceKind.Edge)
                {
                    MySqlGraphWriterSourceQuery.ValidatePhysicalShape(source.Metadata);
                    edges++;
                }

                if (source.Kind is GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge)
                {
                    sourceSupport = GraphQueryQualification.Combine(
                        sourceSupport,
                        MySqlGraphWriterSourceQuery.InspectShape(binding.HostBinding, source));
                }
            }
        }
        catch (GraphQueryException failure) when (failure.Reason is GraphQueryFailureReason.UnsupportedCombination
            or GraphQueryFailureReason.QualificationUndetermined)
        {
            var status = failure.Reason is GraphQueryFailureReason.QualificationUndetermined
                ? GraphSupportStatus.Undetermined
                : GraphSupportStatus.Unsupported;

            return new GraphSupport(
                status,
                [new GraphSupportRequirement("QualifiedCurrentWriterSourcesRequired")]);
        }

        if (requireOriginalSource && edges == 0)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MappedOriginalEdgeSourceRequired")]);
        }

        List<GraphSupportRequirement> requirements =
        [
            new("CompatibleHostMutationTransactionRequired"),
            new("TransactionalNativeSourcesRequired"),
            new("CompleteCurrentWriterProtectionRequired"),
            new("QualifiedAtomicMutationBoundaryRequired"),
        ];

        if (binding.Descriptor.Adjacency is not null)
        {
            requirements.Add(new GraphSupportRequirement("CompleteRetainedAdjacencyCoverageRequired"));
        }

        if (binding.Descriptor.HostReadProofs.Count != 0)
        {
            requirements.Add(new GraphSupportRequirement("CompleteCoordinatedHostProofRequired"));
        }

        return GraphQueryQualification.Combine(
            new GraphSupport(GraphSupportStatus.Conditional, requirements),
            sourceSupport);
    }

    /// <summary>Runs a structure-only ensure without fabricating a typed data claim.</summary>
    internal static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        EnsureAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            null,
            cancellationToken),
        cancellationToken);

    /// <summary>Runs a typed ensure with one actual input object and explicitly declared assignments.</summary>
    internal static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        EnsureAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request.Operation,
            new GraphMutationValues.Input<TData>(request.Mapping, request.Values),
            cancellationToken),
        cancellationToken);

    /// <summary>Runs removal through the same original/derived boundary and exact no-op checks.</summary>
    internal static Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        RemoveAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            cancellationToken),
        cancellationToken);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Verifies actual physical withdrawal rather than trusting an interceptor's affected count.</summary>
    private static async ValueTask RequireDeletedAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> address,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();
        var parameters = new List<MySqlGraphParameter>(address.Count);
        var predicate = table.Match(address, parameters);
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            // WHY: The existing protected original/range owns concurrency exclusion. This
            // constant projection proves withdrawal; it does not replace full-row protection.
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                protection.Frame.Execution.AcquireTransition();

                throw Invalid("The removed authoritative original still exists at its protected native locator.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    private static TKey Canonical<TKey>(
        MySqlGraphWriteProtection.ProtectedRow row
    )
        where TKey : notnull
    {
        var key = row.Source.Key ?? throw Invalid("The actual protected row has no canonical identity.");
        var parts = row.Root.Components(key, row.Values);

        return MySqlGraphProjection.Compose<TKey>(key, parts);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException UnprotectedDomain() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "Every affected declared domain must be known and protected before original data can change.");

    /// <summary>Owns the scalar and proof resources that must outlive failure compensation.</summary>
    internal abstract class Unit<TGraphKey, TResult> : IMySqlGraphMutationUnit<TResult>
        where TGraphKey : notnull
    {
        private MySqlGraphMutationBoundary? _boundary;
        private bool _disposed;
        private List<IDisposable>? _ownedResources;
        private IDisposable? _retirementAdmission;
        private MySqlGraphRuntimeFacts? _runtime;

        protected Unit(
            GraphMutationBinding<TGraphKey> binding,
            CancellationToken cancellationToken,
            GraphExecutionScope? execution = null
        )
        {
            OperationBinding = binding;
            Execution = execution
                ?? MySqlGraphMutationGroup.Find(binding.HostBinding)
                    ?.Execution
                ?? new GraphExecutionScope(binding.Options, cancellationToken);
        }

        protected GraphMutationBinding<TGraphKey> OperationBinding { get; }

        protected MySqlGraphWriteProtection? Protection { get; set; }
        protected GraphMutationValues.Claims? Claims { get; set; }
        protected MySqlGraphNativeProofGuard? SourceGuard { get; private set; }

        /// <inheritdoc />
        public GraphBinding Binding => OperationBinding.HostBinding;

        /// <inheritdoc />
        public GraphExecutionScope Execution { get; }

        /// <inheritdoc />
        public abstract ValueTask<TResult> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        );

        /// <inheritdoc />
        public ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            var admission = _retirementAdmission;
            _retirementAdmission = null;
            admission?.Dispose();

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public virtual async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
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

            var proof = SourceGuard is null
                ? MySqlGraphMutationReconciliation.NoTouchedState
                : await SourceGuard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false);

            var protection = Protection?.ReconcileRollback() ?? MySqlGraphProtectionRollback.Unverified;

            if (!witness.Active
                || witness.AddressFailure is not null
                || proof is MySqlGraphMutationReconciliation.Unverified
                || protection is not MySqlGraphProtectionRollback.NativeLocksRetained)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            return boundary.EffectsMayHaveDispatched
                ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                : MySqlGraphMutationReconciliation.NoTouchedState;
        }

        /// <inheritdoc />
        public virtual void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (!scope.Boundary.CompletionValidated)
            {
                throw Invalid("A local original unit cannot complete before its actual native boundary.");
            }

            SourceGuard?.Complete(scope);
        }

        /// <inheritdoc />
        public virtual ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            Exception? failure = null;
            Release(_retirementAdmission);
            _retirementAdmission = null;

            if (_ownedResources is { } owners)
            {
                for (var index = owners.Count - 1; index >= 0; index--)
                {
                    Release(owners[index]);
                }

                Execution.Release(owners.Count);
                _ownedResources = null;
            }

            Release(Claims);
            Claims = null;
            Release(SourceGuard);
            SourceGuard = null;
            Release(Protection);
            Protection = null;
            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;

            void Release(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    if (_boundary is { } boundary)
                    {
                        if (boundary.PrimaryFailure is not null
                            || failure is not null)
                        {
                            boundary.RecordCleanup(cleanup);
                        }
                        else
                        {
                            failure = cleanup;
                        }
                    }
                    else
                    {
                        failure ??= cleanup;
                    }
                }
            }
        }

        /// <summary>Adopts actual native protection before later endpoint or identity resolution may fail.</summary>
        protected void OwnProtection(
            MySqlGraphWriteProtection protection
        )
        {
            if (Protection is { } existing
                && !ReferenceEquals(existing, protection))
            {
                throw Invalid("An operation cannot replace its already adopted native protection.");
            }

            Protection = protection;
        }

        /// <summary>Retains an actual child capability through complete outer compensation and completion.</summary>
        protected void Own(
            IDisposable owner
        )
        {
            ArgumentNullException.ThrowIfNull(owner);
            ObjectDisposedException.ThrowIf(_disposed, this);
            var reserved = false;

            try
            {
                Execution.Retain(1);
                reserved = true;
                (_ownedResources ??= []).Add(owner);
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(owner, null);

                if (reserved)
                {
                    Execution.Release(1);
                }

                if (cleanup is not null
                    && _boundary is { } boundary)
                {
                    boundary.RecordCleanup(cleanup);
                }

                GraphReadCleanup.Throw(primary);

                throw;
            }
        }

        /// <summary>Captures actual engine facts before a current locking-source failure can abort the Host.</summary>
        protected async ValueTask ReadRuntimeAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphMutationGroup
                .Find(Binding)
                ?.RequireGraph(OperationBinding);

            _boundary = scope.Boundary;
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Closes selected source/dependency ranges and their immutable baseline before any WP source read.
        /// </summary>
        protected async ValueTask ProtectSourceClosureAsync(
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

        /// <summary>Ends before-observation admission without affecting the no-proof reference route.</summary>
        protected void SealSourceBefore() => SourceGuard?.SealSourceBefore();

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
        protected ValueTask VerifyProofsAsync(
            IReadOnlyList<MySqlGraphNativeProofGuard.Observation>? advancing,
            CancellationToken cancellationToken
        )
        {
            if (SourceGuard is null)
            {
                return ValueTask.CompletedTask;
            }

            if (advancing is null)
            {
                return SourceGuard.VerifyUnchangedAsync(cancellationToken);
            }

            return SourceGuard.VerifyAndAdvanceAsync(advancing, cancellationToken);
        }

        /// <summary>Checks the group's outer instance precondition before any child may change its token.</summary>
        protected async ValueTask RequireGroupVersionAsync(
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
        protected async ValueTask PrepareRetiredProofsAsync(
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
        protected ValueTask VerifyRetiredProofsAsync(
            IReadOnlyList<MySqlGraphNativeProofGuard.Observation> advancing,
            CancellationToken cancellationToken
        ) => SourceGuard?.VerifyAndRetireAsync(advancing, cancellationToken) ?? ValueTask.CompletedTask;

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

    private sealed class AddUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphMutationValues.IInput? _input;
        private readonly GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal AddUnit(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken cancellationToken
        )
            : base(request.Binding, cancellationToken)
        {
            _request = request;
            _input = input;
        }

        public override async ValueTask<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = SourceGuard is { } guard
                ? await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, guard, cancellationToken, OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, cancellationToken, OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            var kind = OperationBinding.ResolveKind(_request.Structure);
            var original = Protection.Originals.Count == 0
                ? null
                : Protection.Originals[0];

            await Protection
                .RequireClaimedStructureAsync(original, kind, cancellationToken)
                .ConfigureAwait(false);

            if (original is not null)
            {
                Claims = _input?.Read(original.Source, Execution);

                if (Claims is not null)
                {
                    await Claims
                        .RequireMatchAsync(Protection, original, cancellationToken)
                        .ConfigureAwait(false);
                }

                var existingReceipt = await ReceiptAsync(
                        Protection,
                        original,
                        GraphAddOutcome.AlreadyPresent,
                        cancellationToken)
                    .ConfigureAwait(false);

                SealSourceBefore();
                await VerifyProofsAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                return existingReceipt;
            }

            GraphSourceDescriptor? selected = null;
            MySqlGraphWriteProtection.CreationAddress? creation = null;

            // WHY: ExecuteAsync walks Binding.Descriptor.Sources in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
            {
                var source = Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Edge
                    || (_input is not null && !_input.IsMapped(source)))
                {
                    continue;
                }

                var candidate = await Protection
                    .BindOriginalCreationValuesAsync(source, kind, cancellationToken)
                    .ConfigureAwait(false);

                if (candidate is null)
                {
                    continue;
                }

                if (selected is not null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "More than one mapped source owns this complete original-edge creation.");
                }

                selected = source;
                creation = candidate;
            }

            if (selected is null
                || creation is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "No mapped original source can represent this complete creation request.");
            }

            Claims = _input?.Read(selected, Execution);
            var values = GraphMutationValues.CreationValues(selected, creation.Values, Claims?.Values);
            var affectedProofs = await RequireAffectedAsync(
                    selected,
                    values,
                    static (input, property) =>
                        input.TryGetValue(property, out var value)
                            ? value
                            : throw UnprotectedDomain(),
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var table = new MySqlGraphMutationTable(
                selected.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var affected = await table
                .InsertAsync(Protection, values, cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invalid("Original insertion did not produce exactly one authoritative row.");
            }

            original = await Protection
                .ReadInsertedOriginalAsync(selected, creation, cancellationToken)
                .ConfigureAwait(false);

            if (Claims is not null)
            {
                await Claims
                    .RequireMatchAsync(Protection, original, cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RefreshPrivateAsync(Protection, original, inserted: true, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        Protection,
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var receipt = await ReceiptAsync(Protection, original, GraphAddOutcome.Added, cancellationToken)
                .ConfigureAwait(false);

            await VerifyProofsAsync(affectedProofs, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphMutationGroup
                .Record(
                    scope,
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        0,
                        GraphDirectEdgeChangeKind.Added,
                        receipt.Edge),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return receipt;
        }

        private async ValueTask<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReceiptAsync(
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow original,
            GraphAddOutcome outcome,
            CancellationToken cancellationToken
        )
        {
            var endpoints = await protection
                .ReadOriginalEndpointsAsync(
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken)
                .ConfigureAwait(false);

            GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>? receipt = null;
            Exception? failure = null;

            try
            {
                var from = Canonical<TNodeKey>(endpoints.From);
                var to = Canonical<TNodeKey>(endpoints.To);
                var key = Binding.Descriptor.IsMultigraph
                    ? Canonical<TEdgeKey>(original)
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

                receipt = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    outcome,
                    new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
                        OperationBinding.Graph,
                        key,
                        from,
                        to,
                        endpoints.Kind));
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = endpoints.Release(failure);
            GraphReadCleanup.Throw(failure);

            return receipt ?? throw Invalid("The actual inserted edge produced no canonical receipt.");
        }
    }

    private sealed class RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal RemoveUnit(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        public override async ValueTask<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = SourceGuard is { } guard
                ? await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, guard, cancellationToken, OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, cancellationToken, OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (Protection.Originals.Count == 0)
            {
                SealSourceBefore();
                await VerifyProofsAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    GraphRemoveOutcome.AlreadyAbsent,
                    _request.Key);
            }

            var original = Protection.Originals[0];
            var affectedProofs = await RequireAffectedAsync(
                    original.Source,
                    original,
                    static (row, property) => row.Value(property),
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey>? removedReference = null;

            if (MySqlGraphMutationGroup.Find(Binding) is { CaptureDirect: true })
            {
                var endpoints = await Protection
                    .ReadOriginalEndpointsAsync(
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);

                Exception? failure = null;

                try
                {
                    var from = Canonical<TNodeKey>(endpoints.From);
                    var to = Canonical<TNodeKey>(endpoints.To);
                    var key = Binding.Descriptor.IsMultigraph
                        ? Canonical<TEdgeKey>(original)
                        : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

                    removedReference = new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
                        OperationBinding.Graph,
                        key,
                        from,
                        to,
                        endpoints.Kind);
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                GraphReadCleanup.Throw(endpoints.Release(failure));
            }

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveOriginalAsync(
                        Protection,
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RetirePrivateAsync(Protection, original, cancellationToken)
                .ConfigureAwait(false);

            var table = new MySqlGraphMutationTable(
                original.Source.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var locator = MySqlGraphSourceQuery.Locator(original.Source);
            var address = new Dictionary<IProperty, object?>(locator.Count);

            // WHY: ExecuteAsync appends locator entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < locator.Count; index++)
            {
                address.Add(locator[index], original.Value(locator[index]));
            }

            SealSourceBefore();
            var affected = await table
                .DeleteAsync(Protection, address, cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invalid("Original removal did not affect exactly its protected authoritative row.");
            }

            await RequireDeletedAsync(Protection, table, address, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .VerifyMappedInstanceAsync(Protection, cancellationToken)
                .ConfigureAwait(false);

            await VerifyProofsAsync(affectedProofs, cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            if (removedReference is { } edge)
            {
                await MySqlGraphMutationGroup
                    .Record(
                        scope,
                        new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                            0,
                            GraphDirectEdgeChangeKind.Removed,
                            edge),
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(GraphRemoveOutcome.Removed, _request.Key);
        }
    }
}
