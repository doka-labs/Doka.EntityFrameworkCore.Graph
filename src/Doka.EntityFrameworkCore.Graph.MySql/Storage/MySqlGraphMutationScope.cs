namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Collects raw evidence for the one outer boundary that publishes failure metadata after cleanup.</summary>
/// <remarks>
/// These mutable operation-local facts make no host-usability promise. In particular an inactive entry
/// transaction, a native error number or a successful connection close alone cannot prove a rollback.
/// </remarks>
internal sealed class MySqlGraphMutationBoundary : GraphRelationalMutationBoundary, IMySqlGraphLeaseFailureSink
{
    private bool _claimed;
    private bool _effectsMayHaveDispatched;
    private bool _markerCreationAttempted;
    private bool _markerEstablished;
    private MySqlGraphMutationScope? _scope;

    /// <summary>
    /// Gets the most recent qualified forward ADO failure, separately from primary exception ownership.
    /// </summary>
    internal MySqlGraphNativeCommandFailure? NativeCommandFailure { get; private set; }

    /// <summary>Gets whether opening returned an owned shared native lease.</summary>
    internal bool LeaseAcquired { get; set; }

    /// <summary>Gets whether a genuine completed native InnoDB protection read established participation.</summary>
    internal bool ProtectionEstablished { get; private set; }

    /// <summary>Gets whether creation was attempted, including suppressed or ambiguously failed calls.</summary>
    internal override bool MarkerCreationAttempted => _markerCreationAttempted;

    /// <summary>Gets actual native-read and successful-marker provenance, independently of health samples.</summary>
    internal override bool HasQualifiedRollbackMarker => ProtectionEstablished && _markerEstablished && MarkerCreated;

    /// <summary>Gets sampled completion or compensation activity, or null without a reliable sample.</summary>
    internal bool? FinalTransactionActive { get; set; }

    /// <summary>Gets whether the final native transaction, rental, session and actual database matched.</summary>
    internal bool FinalIdentityVerified { get; set; }

    /// <summary>Gets whether a failed unit may have dispatched effects, independently of later restoration.</summary>
    internal override bool EffectsMayHaveDispatched => _effectsMayHaveDispatched;

    void IMySqlGraphLeaseFailureSink.RecordLeaseCleanup(
        Exception cleanup
    ) => RecordCleanup(cleanup);

    /// <summary>Retains actual execution-origin evidence; cleanup commands never call this producer.</summary>
    internal void RecordNativeCommandFailure(
        MySqlGraphNativeCommandFailure failure
    ) => NativeCommandFailure = failure;

    /// <summary>Binds effect admission to this actual scope without creating a second mutation owner.</summary>
    internal void BindScope(
        MySqlGraphMutationScope scope
    )
    {
        if (!_claimed
            || _scope is not null)
        {
            throw new InvalidOperationException("The native boundary requires exactly one claimed scope.");
        }

        _scope = scope;
    }

    /// <summary>Requires the shared producer-established effect boundary when attached to a real scope.</summary>
    private void RequireEffectBoundary() => _scope?.RequireEffectBoundary();

    /// <summary>Consumes the sealed actual reader before any marker or possible effect is dispatched.</summary>
    internal void EstablishProtection(
        MySqlGraphMutationScope scope,
        MySqlGraphNativeProtectionRead read
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || EffectsMayHaveDispatched
            || MarkerCreationAttempted)
        {
            throw new InvalidOperationException("The original protection boundary is no longer establishable.");
        }

        read.Consume(scope);
        ProtectionEstablished = true;
    }

    /// <summary>Records the attempt before Host marker callbacks or native savepoint work can run.</summary>
    internal void BeginMarkerCreation(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ProtectionEstablished
            || MarkerCreationAttempted
            || EffectsMayHaveDispatched)
        {
            throw new InvalidOperationException("The actual native marker cannot be established at this boundary.");
        }

        _markerCreationAttempted = true;
    }

    /// <summary>Retains completion only after the actual marker call's final aggregate observation.</summary>
    internal void EstablishMarker(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ProtectionEstablished
            || !MarkerCreationAttempted
            || EffectsMayHaveDispatched)
        {
            throw new InvalidOperationException("The native marker completion belongs to another boundary.");
        }

        MarkerCreated = true;
        _markerEstablished = true;
    }

    /// <summary>Retains conservative effect history before a potentially writing producer dispatches.</summary>
    internal void RecordPossibleEffect()
    {
        RequireEffectBoundary();

        // WHY: Native work may execute and then fail before a producer returns its handle. The outer
        // boundary survives that failure; rollback reconciliation must not erase this dispatch history.
        _effectsMayHaveDispatched = true;
    }

    /// <inheritdoc />
    internal override void BeforePrivateEffect() => RecordPossibleEffect();

    /// <summary>Rejects accidental reuse of evidence from a different logical unit, including failed opening.</summary>
    internal void Claim()
    {
        if (_claimed)
        {
            throw new InvalidOperationException("The native mutation facts already belong to a boundary.");
        }

        _claimed = true;
    }
}

/// <summary>Owns a logical marker inside an existing host transaction and the shared native lease.</summary>
/// <remarks>
/// The lifetime is serialized. Complete or compensate before disposal; only the outer owner publishes
/// GraphFailures after disposal. This scope never commits, retries or rolls back the entire host unit.
/// </remarks>
internal sealed class MySqlGraphMutationScope : IGraphRelationalMutationScope<MySqlGraphMutationWitness>
{
    private readonly GraphExecutionScope _execution;
    private Exception? _closeFailure;
    private InstanceEndIntent? _endingInstance;
    private GraphBinding[]? _hostBindings;
    private LifecycleRetirementIntent? _lifecycleRetirements;
    private long _nativeObservationVersion;

    private MySqlGraphNativeTableFacts.Cache? _nativeTableFacts;

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private object? _pendingNativeObservation;
    private MySqlGraphRuntimeFacts? _runtimeFacts;
    private State _state;

    private MySqlGraphMutationScope(
        GraphBinding binding,
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary facts
    )
    {
        Binding = binding;
        Lease = lease;
        _execution = execution;
        Boundary = facts;
        facts.BindScope(this);

        // WHY: A private unpredictable name cannot overwrite the host's own savepoint namespace.
        MarkerName = "doka_graph_"
            + Guid
                .NewGuid()
                .ToString("N", CultureInfo.InvariantCulture);
    }

    internal EndedInstance? Ended { get; private set; }

    /// <summary>Gets the shared session owner for bounded dependent commands and protection consumers.</summary>
    internal MySqlGraphSessionLease Lease { get; }

    /// <summary>Gets the exact captured definition, rental and reference-domain binding for this frame.</summary>
    internal GraphBinding Binding { get; }

    /// <summary>Gets the same execution clock and budgets borrowed by all work in this frame.</summary>
    internal GraphExecutionScope Execution => _execution.Current;

    /// <summary>Gets the captured facts authority shared by this frame and its native protection consumers.</summary>
    internal MySqlGraphMutationBoundary Boundary { get; }

    /// <summary>Gets the optional lifecycle observation; it supplies no protected Host-domain proof.</summary>
    internal MySqlGraphHostProofAuthority.FrameRegistration? NativeFrame { get; private set; }

    internal IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> LifecycleRetirementRows => _lifecycleRetirements
            ?.Rows
        ?? Array.Empty<MySqlGraphWriteProtection.ProtectedRow>();

    /// <summary>Gets this unit's private marker name, including for explicit missing-marker diagnostics.</summary>
    internal string MarkerName { get; }

    ValueTask IGraphRelationalMutationScope<MySqlGraphMutationWitness>.CompleteAsync(
        CancellationToken cancellationToken
    ) => CompleteAsync(cancellationToken);

    ValueTask IGraphRelationalMutationScope<MySqlGraphMutationWitness>.CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    ) => CompensateAsync(primary, cleanupCancellationToken);

    ValueTask<MySqlGraphMutationWitness?> IGraphRelationalMutationScope<MySqlGraphMutationWitness>
        .CaptureWitnessAsync(
            CancellationToken cleanupCancellationToken
        ) => MySqlGraphMutationWitness.CaptureAsync(this, cleanupCancellationToken);

    /// <summary>
    /// Finishes an abandoned marker conservatively and releases the original shared gates exactly once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_state is State.Disposed)
        {
            return;
        }

        RejectPendingBoundary();
        _nativeTableFacts?.Invalidate();

        if (_state is not State.Closed)
        {
            var primary = Boundary.PrimaryFailure
                ?? new InvalidOperationException("The native mutation scope was disposed without completing its unit.");

            await CompensateAsync(primary, CancellationToken.None)
                .ConfigureAwait(false);
        }

        _state = State.Disposed;
        var gatesReleased = false;

        try
        {
            await Lease
                .DisposeAsync()
                .ConfigureAwait(false);

            gatesReleased = true;
        }
        catch (Exception cleanup)
        {
            // WHY: Only this known replay of our explicit close is deduplicated; arbitrary aggregates stay intact.
            if (ReferenceEquals(_closeFailure, cleanup))
            {
                // WHY: Lease disposal has awaited that completed close inside its gate-release finally.
                gatesReleased = true;
            }
            else
            {
                Boundary.RecordCleanup(cleanup);
            }
        }
        finally
        {
            // WHY: A rejected pending explicit close has not entered the lease's release finally.
            Boundary.GatesReleased = gatesReleased;

            if (gatesReleased)
            {
                NativeFrame?.Dispose();
                NativeFrame = null;
            }
        }
    }

    /// <summary>Freezes the exact finite definition bindings borrowed by this existing Host-save frame.</summary>
    /// <remarks>Later acquisitions may reuse a subset, but cannot replace bindings or widen the envelope.</remarks>
    internal void BindHostDefinitions(
        IReadOnlyList<GraphBinding> bindings
    )
    {
        ArgumentNullException.ThrowIfNull(bindings);
        Validate(CancellationToken.None);

        if (_hostBindings is not null)
        {
            // WHY: Validate each requested Host binding before the captured binding array becomes this frame's
            // envelope.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < bindings.Count; index++)
            {
                RequireHostBinding(bindings[index]);
            }

            return;
        }

        if (Boundary.EffectsMayHaveDispatched
            || bindings.Count == 0)
        {
            throw new InvalidOperationException(
                "Host definitions must be closed before this frame can dispatch any possible effect.");
        }

        var captured = new GraphBinding[bindings.Count];
        var unique = new HashSet<GraphBinding>(ReferenceEqualityComparer.Instance);
        var count = 0;

        for (var index = 0; index < captured.Length; index++)
        {
            var binding = bindings[index];
            ArgumentNullException.ThrowIfNull(binding);
            ValidateHostBinding(binding);

            if (unique.Add(binding))
            {
                captured[count++] = binding;
            }
        }

        // WHY: Caller-owned collections and freshly created equivalent bindings cannot widen
        // the finite permission boundary after native protection has begun.
        Array.Resize(ref captured, count);
        _hostBindings = captured;
    }

    /// <summary>Resolves only a definition already admitted to this actual frame's closed envelope.</summary>
    internal GraphBinding ResolveHostBinding(
        GraphModelDescriptor definition
    )
    {
        if (ReferenceEquals(Binding.Descriptor, definition))
        {
            return Binding;
        }

        if (_hostBindings is not null)
        {
            foreach (var binding in _hostBindings)
            {
                if (ReferenceEquals(binding.Descriptor, definition))
                {
                    return binding;
                }
            }
        }

        throw new InvalidOperationException("The selected definition is outside this frame's closed envelope.");
    }

    /// <summary>Requires an original captured binding without granting a Local/Bootstrap mutation permit.</summary>
    internal void RequireHostBinding(
        GraphBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        Validate(CancellationToken.None);

        if (_hostBindings is not null)
        {
            // WHY: Stop at the exact captured binding instance before the existing unmatched-binding rejection.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var bindingItem in _hostBindings)
            {
                if (ReferenceEquals(bindingItem, binding))
                {
                    return;
                }
            }
        }

        throw new InvalidOperationException("The Host definition is outside this frame's closed binding envelope.");
    }

    /// <summary>Records an actual withdrawn instance only after its real retained before owners are verified.</summary>
    internal async ValueTask RecordEndedInstanceAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || owners.Count == 0
            || Ended is not null)
        {
            throw new InvalidOperationException("An ended instance requires its actual retained before owners.");
        }

        // WHY: Validate instance-owner addresses before recording native absence evidence for the ended instance.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ownerIndex = 0; ownerIndex < owners.Count; ownerIndex++)
        {
            var owner = owners[ownerIndex];

            if (owner.Source.Kind is not GraphSourceKind.Instance)
            {
                throw new InvalidOperationException("An ended instance cannot be proved by another source role.");
            }

            _ = protection.LifecycleAddress(owner);
        }

        await protection
            .RequireLifecycleInstanceAbsentAsync(cancellationToken)
            .ConfigureAwait(false);

        Ended = new EndedInstance(this, protection);
    }

    /// <summary>Lends exact before-protected lifecycle owners to the explicitly nested Host save.</summary>
    internal IDisposable AdmitLifecycleRetirements(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows
    )
    {
        Validate(CancellationToken.None);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || _lifecycleRetirements is not null)
        {
            throw new InvalidOperationException("Lifecycle retirement requires its unique actual frame owner.");
        }

        // WHY: Validate each retained lifecycle address before storing the nested Host save admission.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];

            _ = protection.LifecycleAddress(row);
        }

        Execution.Retain(rows.Count);

        try
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var admission = new LifecycleRetirementIntent(this, rows.ToArray());
            _lifecycleRetirements = admission;

            return admission;
        }
        catch
        {
            Execution.Release(rows.Count);

            throw;
        }
    }

    /// <summary>Admits ending only for actual retained instance-owner rows in this same native frame.</summary>
    internal IDisposable BeginInstanceEnd(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners
    )
    {
        Validate(CancellationToken.None);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || _endingInstance is not null
            || owners.Count == 0)
        {
            throw new InvalidOperationException("Instance ending requires its unique actual protected owner set.");
        }

        // WHY: Require actual instance-source owner addresses before creating the instance-end intent.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ownerIndex = 0; ownerIndex < owners.Count; ownerIndex++)
        {
            var owner = owners[ownerIndex];

            if (owner.Source.Kind is not GraphSourceKind.Instance)
            {
                throw new InvalidOperationException("Instance ending cannot be admitted by another source role.");
            }

            _ = protection.LifecycleAddress(owner);
        }

        var intent = new InstanceEndIntent(this, protection);
        _endingInstance = intent;

        return intent;
    }

    /// <summary>Verifies actual authoritative absence for this exact admitted ending instance.</summary>
    internal async ValueTask<bool> TryVerifyEndingInstanceAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_endingInstance is not { } ending
            || !ReferenceEquals(protection.Frame, this)
            || !ReferenceEquals(protection.Descriptor, ending.Protection.Descriptor))
        {
            return false;
        }

        ending.Protection.Validate();
        var key = protection
                .Descriptor
                .Sources
                .Select(source => source.GraphKey)
                .FirstOrDefault(candidate => candidate is not null)
            ?? throw new InvalidOperationException("An admitted instance has no complete native graph coordinates.");

        var comparison = await MySqlGraphNativeLiteralEquality
            .CompareKeysAsync(
                this,
                key,
                protection.GraphKey.Split(key),
                ending.Protection.GraphKey.Split(key),
                cancellationToken)
            .ConfigureAwait(false);

        if (comparison != 0)
        {
            return false;
        }

        await protection
            .RequireLifecycleInstanceAbsentAsync(cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>Shares successful native/table facts without caching transaction activity or final health.</summary>
    internal async ValueTask<MySqlGraphRuntimeFacts> GetRuntimeFactsAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_runtimeFacts is { } cached)
        {
            return cached;
        }

        var facts = await MySqlGraphRuntimeFacts
            .ReadAsync(Lease, _execution, cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        // WHY: Failed or unfinished qualification is never published. This serialized frame owns
        // one shared consumed-table cache; entry/final activity and DATABASE probes remain fresh.
        _runtimeFacts = facts;

        return facts;
    }

    /// <summary>Gets lazy forward-scope table facts while the actual native metadata locks remain held.</summary>
    internal MySqlGraphNativeTableFacts.Cache GetNativeTableFactsCache()
    {
        Validate(CancellationToken.None);

        return _nativeTableFacts ??= new MySqlGraphNativeTableFacts.Cache(this);
    }

    /// <summary>Captures the actual Host frame without creating a marker before native participation.</summary>
    /// <remarks>The caller creates the facts before opening, so even acquisition failure has an outer owner.</remarks>
    internal static async ValueTask<MySqlGraphMutationScope> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary facts,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(facts);
        facts.Claim();
        MySqlGraphMutationScope? scope = null;

        try
        {
            binding.Validate();
            execution.Checkpoint(cancellationToken);
            binding.ValidateReferenceAddress();
            var transaction = binding.Context.GetService<IRelationalConnection>()
                    .CurrentTransaction
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.IncompatibleReadView,
                    "A graph mutation requires an existing host transaction.");

            var lease = await MySqlGraphSessionLease
                .OpenAsync(
                    binding.Rental,
                    execution,
                    transaction,
                    facts,
                    cancellationToken)
                .ConfigureAwait(false);

            facts.LeaseAcquired = true;
            scope = new MySqlGraphMutationScope(binding, lease, execution, facts);
            lease.BindMutationBoundary(facts);
            var authority = lease.HostProofAuthority;

            if (authority is { IsRetired: false }
                && lease.NativeTransaction is { } nativeTransaction
                && authority.Matches(lease.NativeConnection, nativeTransaction))
            {
                scope.NativeFrame = authority.EnterFrame(scope);
            }
            else
            {
                // WHY: An unrelated old proof epoch cannot prohibit an ordinary graph frame in a
                // new Host transaction. Actual proof preparation separately requires a current epoch.
                authority?.Retire();
            }

            var entry = await MySqlGraphRuntimeFacts
                .ReadTransactionStateAsync(
                    lease,
                    execution,
                    cancellationToken)
                .ConfigureAwait(false);

            facts.EntryTransactionActive = entry.Active;
            lease.HostProofAuthority?.ObserveActivity(entry.Active);
            scope.ValidateAddress(entry.Database);

            if (facts.EntryTransactionActive is not true)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.IncompatibleReadView,
                    "The required native host transaction is not active at mutation entry.");
            }

            var current = scope.CurrentTransaction();
            facts.SupportsSavepoints = current.SupportsSavepoints;

            scope.Validate(cancellationToken);

            return scope;
        }
        catch (Exception primary)
        {
            facts.RecordPrimary(primary);

            if (scope is not null)
            {
                // WHY: The canceled forward token cannot prevent compensation of an acquired marker.
                await scope
                    .CompensateAsync(primary, CancellationToken.None)
                    .ConfigureAwait(false);

                await scope
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>Establishes the one marker after a real completed protection read and before any effect.</summary>
    internal async ValueTask EstablishRollbackMarkerAsync(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!ReferenceEquals(_pendingNativeObservation, read))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native rollback boundary requires its owning pending protection completion.");
        }

        if (Boundary.ProtectionEstablished)
        {
            read.Consume(this);
            RequireEstablishedBoundary();

            return;
        }

        Boundary.EstablishProtection(this, read);

        if (Boundary.SupportsSavepoints is false)
        {
            // WHY: This accepted fallback leaves full-unit failure recovery with the Host.
            // It never fabricates a local marker or a restored-prefix outcome.
            return;
        }

        var diagnostics = Lease.Context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>()
                as MySqlGraphNativeMarkerDiagnostics
            ?? throw new InvalidOperationException("The actual native marker diagnostics are unavailable.");

        using var call = diagnostics.Observe(this, MySqlGraphNativeMarkerAction.Create);
        Boundary.BeginMarkerCreation(this);
        _state = State.EstablishingMarker;

        try
        {
            using var observation = ObserveMarker();
            await CurrentTransaction()
                .CreateSavepointAsync(MarkerName, cancellationToken)
                .ConfigureAwait(false);

            call.RequireCompleted();
            _state = State.Active;
            Validate(cancellationToken);
            Boundary.EstablishMarker(this);
        }
        catch
        {
            _state = State.MarkerFailed;

            throw;
        }
    }

    /// <summary>Reserves this frame before its actual native table producer awaits preparation or dispatch.</summary>
    internal void BeginProtectionRead(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_pendingNativeObservation is not null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Another actual native observation is still pending.");
        }

        read.RequireOpeningOwner(this);
        _pendingNativeObservation = read;
    }

    /// <summary>Requires the unchanged actual producer without conferring a closed-reader receipt.</summary>
    internal void RequirePendingProtectionRead(
        MySqlGraphNativeProtectionRead read
    )
    {
        Validate(CancellationToken.None);

        if (!ReferenceEquals(_pendingNativeObservation, read))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The actual native table producer no longer owns this frame's pending observation.");
        }
    }

    /// <summary>Adopts the same pending producer after cleanup without releasing its preparation lifetime.</summary>
    internal ProtectionCompletion BeginProtectionCompletion(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequirePendingProtectionRead(read);
        read.RequireCompletionOwner(this);

        return new ProtectionCompletion(this, read);
    }

    /// <summary>Retains a real held range while its exact mapped table is observed through native catalogs.</summary>
    internal NativeObservation BeginNativeMetadataObservation(
        MySqlGraphPhysicalSource.Range heldRange,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        heldRange.RequireCurrent(this);

        if (!ReferenceEquals(heldRange.Table.Metadata, metadata)
            || !ReferenceEquals(metadata.Model, Lease.Context.Model))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native metadata observation requires its held range's exact mapped table.");
        }

        return BeginNativeObservation(heldRange, cancellationToken);
    }

    /// <summary>Retains this actual frame through a read-only scalar observation and its reader cleanup.</summary>
    /// <remarks>This loan supplies neither native participation nor permission to establish a marker.</remarks>
    internal NativeObservation BeginNativeScalarObservation(
        CancellationToken cancellationToken
    ) => BeginNativeObservation(this, cancellationToken);

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private NativeObservation BeginNativeObservation(
        object owner,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_pendingNativeObservation is not null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Another actual native observation is still pending.");
        }

        var version = checked(_nativeObservationVersion + 1);
        _pendingNativeObservation = owner;
        _nativeObservationVersion = version;

        return new NativeObservation(this, owner, version);
    }

    /// <summary>Guards every original, private, derived or lent EF effect with the same actual boundary.</summary>
    internal void RequireEffectBoundary()
    {
        Validate(CancellationToken.None);

        if (_pendingNativeObservation is not null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Native effects cannot advance a pending native observation.");
        }

        RequireEstablishedBoundary();
    }

    private void RequireEstablishedBoundary()
    {
        if (!Boundary.ProtectionEstablished
            || Boundary.SupportsSavepoints is null
            || Boundary is { SupportsSavepoints: true, HasQualifiedRollbackMarker: false })
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "A native effect requires its actual protection read and qualified rollback boundary.");
        }
    }

    /// <summary>Checks forward work without admitting changes after completion or compensation has begun.</summary>
    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        RequireActive();

        try
        {
            Lease.ValidateNativeTransaction();
            NativeFrame?.Validate();

            if (_hostBindings is not null)
            {
                foreach (var binding in _hostBindings)
                {
                    ValidateHostBinding(binding);
                }
            }
        }
        catch
        {
            // WHY: Facts observed under a former rental, native epoch or frame cannot be
            // recovered by a later cache hit. Ordinary cancellation does not change that epoch.
            _nativeTableFacts?.Invalidate();

            throw;
        }

        Execution.Checkpoint(cancellationToken);
    }

    /// <summary>Releases the marker, verifies native activity and closes the owned open reference.</summary>
    /// <remarks>The gates remain held until the outer owner has consumed the final evidence and disposes.</remarks>
    internal async ValueTask CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        RequireActive();
        RejectPendingBoundary();
        _nativeTableFacts?.Invalidate();
        NativeFrame?.Validate();
        _state = State.Completing;

        try
        {
            Lease.ValidateNativeTransaction();
            Execution.Checkpoint(cancellationToken);

            if (Boundary.MarkerCreated)
            {
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Release);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .ReleaseSavepointAsync(MarkerName, cancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerReleased = true;
            }

            await VerifyCompletionActivityAsync(cancellationToken)
                .ConfigureAwait(false);

            await CloseAsync()
                .ConfigureAwait(false);

            Boundary.CompletionValidated = true;
            _state = State.Closed;
        }
        catch (Exception primary)
        {
            Boundary.RecordPrimary(primary);
            _state = State.CompletionFailed;

            throw;
        }
    }

    /// <summary>Attempts marker rollback, release, native evidence and close using only the cleanup token.</summary>
    /// <remarks>
    /// Every independent failure is retained in order; this helper neither annotates nor rethrows the primary.
    /// </remarks>
    internal async ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    )
    {
        if (_state is State.Closed or State.Disposed)
        {
            throw new InvalidOperationException("The native mutation boundary has already finished.");
        }

        RejectPendingBoundary();
        Boundary.RecordPrimary(primary);
        _state = State.Compensating;
        _nativeTableFacts?.Invalidate();
        Boundary.FinalIdentityVerified = false;
        Boundary.FinalTransactionActive = null;

        if (Boundary is { MarkerCreated: true, MarkerReleased: false })
        {
            try
            {
                cleanupCancellationToken.ThrowIfCancellationRequested();
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Rollback);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .RollbackToSavepointAsync(MarkerName, cleanupCancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerRolledBack = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }

            try
            {
                cleanupCancellationToken.ThrowIfCancellationRequested();
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Release);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .ReleaseSavepointAsync(MarkerName, cleanupCancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerReleased = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        var final = await MySqlGraphRuntimeFacts
            .TryReadCleanupTransactionStateAsync(
                Lease,
                Boundary,
                cleanupCancellationToken)
            .ConfigureAwait(false);

        if (final is { } observed)
        {
            try
            {
                Boundary.FinalTransactionActive = observed.Active;
                Lease.HostProofAuthority?.ObserveActivity(observed.Active);
                ValidateAddress(observed.Database);
                Boundary.FinalIdentityVerified = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        try
        {
            await CloseAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            // WHY: A failed completion close is the same attempted Task, not an independent cleanup cause.
            if (!ReferenceEquals(primary, cleanup))
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        _state = State.Closed;
    }

    /// <summary>Tags only this existing frame's actual marker call; public events do not carry marker names.</summary>
    private MySqlGraphHostProofAuthority.MarkerObservation ObserveMarker() => NativeFrame?.ObserveMarker() ?? default;

    private MySqlGraphNativeMarkerDiagnostics MarkerDiagnostics() => Lease
                .Context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>()
            as MySqlGraphNativeMarkerDiagnostics
        ?? throw new InvalidOperationException("The actual native marker diagnostics are unavailable.");

    /// <summary>Validates the complete captured binding envelope during same-lease cleanup observation.</summary>
    internal void ValidateCleanupAddress(
        string? database
    ) => ValidateAddress(database);

    private async ValueTask VerifyCompletionActivityAsync(
        CancellationToken cancellationToken
    )
    {
        var final = await MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(
                Lease,
                _execution,
                cancellationToken)
            .ConfigureAwait(false);

        Boundary.FinalTransactionActive = final.Active;
        Lease.HostProofAuthority?.ObserveActivity(final.Active);
        ValidateAddress(final.Database);
        Boundary.FinalIdentityVerified = true;

        if (Boundary.FinalTransactionActive is not true)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The native host transaction ended before graph mutation completion.");
        }
    }

    private void ValidateAddress(
        string? database
    )
    {
        Binding.ReferenceProvider.ValidateExecutionAddress(
            Binding.ReferenceDomain.StoreAddress,
            Lease.NativeConnection,
            database);

        if (_hostBindings is not null)
        {
            foreach (var binding in _hostBindings)
            {
                ValidateHostBinding(binding);
                binding.ReferenceProvider.ValidateExecutionAddress(
                    binding.ReferenceDomain.StoreAddress,
                    Lease.NativeConnection,
                    database);
            }
        }
    }

    private void ValidateHostBinding(
        GraphBinding binding
    )
    {
        binding.ValidateReferenceAddress();

        if (!ReferenceEquals(binding.Context, Binding.Context)
            || !ReferenceEquals(binding.Context.Model, Binding.Context.Model)
            || !StringComparer.Ordinal.Equals(binding.Descriptor.ProviderName, Binding.Descriptor.ProviderName))
        {
            throw new InvalidOperationException(
                "A Host definition must borrow this frame's original context, model and native provider.");
        }

        Lease.ValidateChildRental(binding.Rental);
    }

    private IDbContextTransaction CurrentTransaction()
    {
        Lease.ValidateNativeTransaction();

        return Lease.Connection.CurrentTransaction
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The native host transaction wrapper is no longer available.");
    }

    private async ValueTask CloseAsync()
    {
        try
        {
            await Lease
                .CloseOpenReferenceAsync()
                .ConfigureAwait(false);

            Boundary.CloseCompleted = true;
        }
        catch (Exception failure)
        {
            _closeFailure = failure;

            throw;
        }
    }

    private void RequireActive()
    {
        if (_state is not State.Active)
        {
            throw new InvalidOperationException("The native mutation scope no longer admits forward work.");
        }
    }

    private void RejectPendingBoundary()
    {
        if (_pendingNativeObservation is not null
            || _state is State.EstablishingMarker or State.Completing or State.Compensating)
        {
            throw new InvalidOperationException("Await the serialized native mutation boundary before disposal.");
        }
    }

    /// <summary>Returns only this exact producer after successful completion or finished failure cleanup.</summary>
    internal void EndProtectionRead(
        MySqlGraphNativeProtectionRead read
    )
    {
        if (ReferenceEquals(_pendingNativeObservation, read))
        {
            _pendingNativeObservation = null;
        }
    }

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private void EndNativeObservation(
        object owner,
        long version
    )
    {
        // WHY: A copied earlier loan can outlive its disposal. Its matching owner alone
        // must not release a newer observation on that same frame or retained range.
        if (_nativeObservationVersion == version
            && ReferenceEquals(_pendingNativeObservation, owner))
        {
            _pendingNativeObservation = null;
        }
    }

    /// <summary>Retains real current absence on the same still-owned native mutation frame.</summary>
    internal sealed class EndedInstance
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly MySqlGraphMutationScope _scope;

        internal EndedInstance(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection protection
        )
        {
            _scope = scope;
            _protection = protection;
        }

        internal async ValueTask RequireCurrentAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphKey,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(frame, _scope)
                || !ReferenceEquals(frame.Ended, this)
                || !ReferenceEquals(binding.Context, frame.Lease.Context)
                || !ReferenceEquals(binding.Descriptor, _protection.Descriptor))
            {
                throw new InvalidOperationException("The ended-instance evidence belongs to another native owner.");
            }

            frame.Lease.ValidateChildRental(binding.Rental);
            frame.Validate(cancellationToken);
            var key = binding
                .Descriptor
                .Sources
                .Select(source => source.GraphKey)
                .First(candidate => candidate is not null)!;

            var compared = await MySqlGraphNativeLiteralEquality
                .CompareKeysAsync(
                    frame,
                    key,
                    _protection.GraphKey.Split(key),
                    graphKey.Split(key),
                    cancellationToken)
                .ConfigureAwait(false);

            if (compared != 0)
            {
                throw new InvalidOperationException("The ended-instance evidence addresses another graph instance.");
            }

            await _protection
                .RequireLifecycleInstanceAbsentAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class LifecycleRetirementIntent : IDisposable
    {
        private readonly MySqlGraphWriteProtection.ProtectedRow[] _rows;
        private readonly MySqlGraphMutationScope _scope;

        private bool _disposed;

        public LifecycleRetirementIntent(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection.ProtectedRow[] rows
        )
        {
            _scope = scope;
            _rows = rows;
            Rows = Array.AsReadOnly(rows);
        }

        internal IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> Rows { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (ReferenceEquals(_scope._lifecycleRetirements, this))
            {
                _scope._lifecycleRetirements = null;
            }

            _scope.Execution.Release(_rows.Length);
            Array.Clear(_rows);
        }
    }

    private sealed class InstanceEndIntent
        : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;

        public InstanceEndIntent(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection protection
        )
        {
            _scope = scope;
            Protection = protection;
        }

        internal MySqlGraphWriteProtection Protection { get; }

        public void Dispose()
        {
            if (ReferenceEquals(_scope._endingInstance, this))
            {
                _scope._endingInstance = null;
            }
        }
    }

    /// <summary>Returns only this exact read-only observation; it grants no protection or marker receipt.</summary>
    internal readonly struct NativeObservation : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;

        // WHY: The owner is an identity token of the observing component, which differs per observer kind; the
        // scope compares it only by reference.
        private readonly object _owner;
        private readonly long _version;

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        public NativeObservation(
            MySqlGraphMutationScope scope,
            object owner,
            long version
        )
        {
            _scope = scope;
            _owner = owner;
            _version = version;
        }

        /// <summary>Requires this exact pending metadata loan and its held native table owner.</summary>
        internal void RequireMetadataCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope expectedFrame,
            MySqlGraphPhysicalSource.Range heldRange,
            IEntityType metadata,

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
            CancellationToken cancellationToken
        )
        {
            if (_scope is null
                || !ReferenceEquals(_scope, expectedFrame)
                || !ReferenceEquals(_owner, heldRange)
                || _scope._nativeObservationVersion != _version
                || !ReferenceEquals(_scope._pendingNativeObservation, _owner)
                || !ReferenceEquals(heldRange.Table.Metadata, metadata)
                || !ReferenceEquals(metadata.Model, _scope.Lease.Context.Model))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native metadata observation is not this frame and range's exact current pending loan.");
            }

            heldRange.RequireCurrent(_scope);
            _scope.Validate(cancellationToken);
        }

        /// <summary>Requires this exact pending scalar loan on its unchanged actual frame.</summary>
        internal void RequireScalarCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope expectedFrame,
            CancellationToken cancellationToken
        )
        {
            if (_scope is null
                || !ReferenceEquals(_scope, expectedFrame)
                || !ReferenceEquals(_owner, _scope)
                || _scope._nativeObservationVersion != _version
                || !ReferenceEquals(_scope._pendingNativeObservation, _owner))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native scalar observation is not this frame's exact current pending loan.");
            }

            _scope.Validate(cancellationToken);
        }

        /// <inheritdoc />
        public void Dispose() => _scope.EndNativeObservation(_owner, _version);
    }

    /// <summary>Returns only the owning completion loan without closing or compensating its shared scope.</summary>
    internal readonly struct ProtectionCompletion : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;
        private readonly MySqlGraphNativeProtectionRead _read;

        public ProtectionCompletion(
            MySqlGraphMutationScope scope,
            MySqlGraphNativeProtectionRead read
        )
        {
            _scope = scope;
            _read = read;
        }

        /// <inheritdoc />
        public void Dispose() => _scope.EndProtectionRead(_read);
    }

    /// <summary>Separates forward work, awaited cleanup and gate release without an additional task owner.</summary>
    private enum State : byte
    {
        Active,
        EstablishingMarker,
        MarkerFailed,
        Completing,
        CompletionFailed,
        Compensating,
        Closed,
        Disposed,
    }
}
