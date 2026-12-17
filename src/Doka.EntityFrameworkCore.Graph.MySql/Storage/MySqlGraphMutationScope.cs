namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns a logical marker inside an existing host transaction and the shared native lease.</summary>
/// <remarks>
/// The lifetime is serialized. Complete or compensate before disposal; only the outer owner publishes
/// GraphFailures after disposal. This scope never commits, retries or rolls back the entire host unit.
/// </remarks>
internal sealed partial class MySqlGraphMutationScope : IGraphRelationalMutationScope<MySqlGraphMutationWitness>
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

    /// <summary>Gets or sets the first owner lending native ranges within this frame.</summary>
    internal MySqlGraphWriteProtection? LocalScopeOwner { get; set; }

    /// <summary>Gets or sets the qualified instance barrier for this group's original transaction.</summary>
    internal MySqlGraphJournalLease? Journal { get; set; }

    /// <summary>Gets or sets the event source of a group that consists of one verified Host save.</summary>
    internal MySqlGraphJournalLease? SavedChanges { get; set; }

    /// <summary>Gets or sets whether this delta group can qualify its source inventory at first inspection.</summary>
    internal bool BatchSourceInventory { get; set; }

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

    internal IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> LifecycleRetirementRows
        => _lifecycleRetirements?.Rows ?? Array.Empty<MySqlGraphWriteProtection.ProtectedRow>();

    /// <summary>Gets this unit's private marker name, including for explicit missing-marker diagnostics.</summary>
    internal string MarkerName { get; }

    ValueTask<MySqlGraphMutationWitness?> IGraphRelationalMutationScope<MySqlGraphMutationWitness>.CaptureWitnessAsync(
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

        LocalScopeOwner = null;
        Journal = null;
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

    /// <summary>Validates the complete captured binding envelope during same-lease cleanup observation.</summary>
    internal void ValidateCleanupAddress(
        string? database
    ) => ValidateAddress(database);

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
