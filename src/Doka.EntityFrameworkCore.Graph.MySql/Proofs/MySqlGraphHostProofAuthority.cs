namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains one observed native epoch without granting a Host save or a graph proof.</summary>
/// <remarks>
/// This payload belongs to the existing physical-connection lease entry. Its persistent membership
/// keys are opaque; rental and entity references remain with their scoped owners. A live frame and
/// loan borrow their existing operation owners only until their explicit release.
/// </remarks>
internal sealed class MySqlGraphHostProofAuthority
{
    private readonly MySqlConnection _connection;
    private readonly string _database;
    private readonly Lock _gate = new();
    private readonly int _serverThread;
    private FrameRegistration? _frame;

    private EfLoan? _loan;

    // WHY: Participants are identity tokens of different borrowing components; the set compares them only by
    // reference through ReferenceEqualityComparer.
    private HashSet<object>? _participants;
    private List<ProofProgress>? _proofs;
    private bool _retired;

    internal MySqlGraphHostProofAuthority(
        MySqlConnection connection,
        DbTransaction transaction,
        bool observedEfBirth
    )
    {
        _connection = connection;
        Transaction = transaction;
        _serverThread = connection.ServerThread;
        _database = connection.Database;
        ObservedEfBirth = observedEfBirth;
    }

    /// <summary>Gets whether the final unsuppressed EF begin pipeline supplied this exact native transaction.</summary>
    internal bool ObservedEfBirth { get; }

    /// <summary>Gets the native transaction identity; scalar EF IDs never substitute for it.</summary>
    internal DbTransaction Transaction { get; }

    /// <summary>Gets whether this epoch has permanently lost its lifecycle eligibility.</summary>
    internal bool IsRetired
    {
        get
        {
            lock (_gate)
            {
                return _retired;
            }
        }
    }

    /// <summary>Revokes an epoch only when the existing producer has actually observed native inactivity.</summary>
    internal void ObserveActivity(
        bool active
    )
    {
        if (!active)
        {
            // WHY: A tagged command can fail with a recoverable native error or a whole-transaction
            // abort. The existing fresh activity query distinguishes them; error numbers never do.
            Retire();
        }
    }

    /// <summary>Compares the real native tuple without opening a connection or performing IO.</summary>
    internal bool Matches(
        DbConnection connection,
        DbTransaction transaction
    ) => ReferenceEquals(connection, _connection)
        && ReferenceEquals(transaction, Transaction)
        && _connection.State is ConnectionState.Open
        && _connection.ServerThread == _serverThread
        && StringComparer.Ordinal.Equals(_connection.Database, _database)
        && ReferenceEquals(Transaction.Connection, _connection);

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    /// <summary>Joins one actual live rental; the returned handle owns only its own opaque membership.</summary>
    internal Participation Join(
        MySqlGraphSessionLease lease,
        GraphContextRental rental
    )
    {
        lease.ValidateChildRental(rental);
        RequireNative(lease.NativeConnection, lease.NativeTransaction);
        var key = new object();

        lock (_gate)
        {
            RequireCurrent();

            // WHY: An observed begin need not ever join a rental. Allocate membership storage
            // only for an actual participant and release its peak capacity when the epoch retires.
            (_participants ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(key);
        }

        return new Participation(this, key, rental);
    }

    /// <summary>Observes one existing logical frame; this is lifecycle protection, not B/P evidence.</summary>
    internal FrameRegistration EnterFrame(
        MySqlGraphMutationScope scope
    )
    {
        scope.Lease.ValidateNativeTransaction();
        RequireNative(scope.Lease.NativeConnection, scope.Lease.NativeTransaction);
        var registration = new FrameRegistration(this, scope);

        lock (_gate)
        {
            RequireCurrent();

            if (_frame is not null)
            {
                throw Invalid("A different live graph frame already owns this native epoch.");
            }

            _frame = registration;
        }

        return registration;
    }

    /// <summary>Rejects native completion before IO when an existing frame still owns its boundary.</summary>
    internal void BeforeCompletion(
        DbTransaction transaction
    )
    {
        Exception? rejection = null;
        EfLoan? loan;

        lock (_gate)
        {
            if (!ReferenceEquals(transaction, Transaction))
            {
                return;
            }

            if (_frame is { } frame)
            {
                rejection = frame.Rejection ??= Invalid(
                    "The Host cannot commit or roll back while a graph frame still owns its native boundary.");
            }
            else
            {
                _retired = true;
                _participants = null;
                _proofs = null;
            }

            loan = _loan;
        }

        // WHY: Releasing a child rental gate may invoke another owner. Metadata locks never
        // enclose rental validation, external callbacks, EF calls or disposal.
        loan?.Dispose();
        GraphReadCleanup.Throw(rejection);
    }

    /// <summary>Retires this epoch permanently without claiming whether the native transaction completed.</summary>
    internal void Retire()
    {
        EfLoan? loan;

        lock (_gate)
        {
            _retired = true;
            _participants = null;
            _proofs = null;

            if (_frame is { } frame)
            {
                frame.Rejection ??= Invalid("The observed native epoch ended or changed during this graph frame.");
            }

            loan = _loan;
        }

        loan?.Dispose();
    }

    /// <summary>Retires uncertain external command use without guessing whether EF will wrap its failure.</summary>
    internal void CommandFailed(
        DbCommand command,
        Guid commandId
    )
    {
        lock (_gate)
        {
            if (_frame is { } graph
                && IsGraphCommand(graph, command, commandId))
            {
                // WHY: The actual Graph producer owns this tagged dispatch and its qualified
                // recovery, including benign1062 plus full reread. SQL text is never its authority.
                return;
            }

            if (_loan is not null
                && _frame is { } owner)
            {
                // WHY: EF may still roll back/release its savepoint before its executor returns.
                // Keep the exact loan to observe swallowed cleanup; the actual outer owner later
                // reconciles its protected proof state or requires Host abort.
                owner.Rejection ??= Invalid("An admitted EF child command failed before reconciliation.");

                return;
            }
        }

        Retire();
    }

    /// <summary>Observes actual Graph-owned dispatch on the already held frame, without another registry.</summary>
    internal DispatchObservation ObserveGraphDispatch(
        MySqlGraphSessionLease lease,
        bool cleanup
    )
    {
        lock (_gate)
        {
            if (_frame is not { } frame
                || !ReferenceEquals(frame.Scope.Lease, lease))
            {
                return default;
            }

            if (frame.GraphDispatchDepth != 0)
            {
                throw Invalid("Await the original Graph dispatch before beginning another native command.");
            }

            frame.GraphDispatchVersion = checked(frame.GraphDispatchVersion + 1);
            frame.GraphDispatchDepth = 1;
            frame.GraphDispatchCleanup = cleanup;
            frame.GraphCommandId = Guid.Empty;
            frame.GraphCommand = null;

            return new DispatchObservation(this, frame, frame.GraphDispatchVersion);
        }
    }

    /// <summary>Gets only the actual already held frame's boundary for one preserving per-lease logger.</summary>
    internal MySqlGraphMutationBoundary? BoundaryFor(
        MySqlGraphSessionLease lease
    )
    {
        lock (_gate)
        {
            return _frame is { } frame && ReferenceEquals(frame.Scope.Lease, lease)
                ? frame.Scope.Boundary
                : null;
        }
    }

    /// <summary>Binds the actual framework execution ID and command at its producer's direct logger callback.</summary>
    internal void BindGraphCommand(
        MySqlGraphSessionLease lease,
        Guid commandId,
        DbCommand? command
    )
    {
        lock (_gate)
        {
            if (_frame is { GraphDispatchDepth: > 0 } frame
                && ReferenceEquals(frame.Scope.Lease, lease))
            {
                frame.GraphCommandId = commandId;
                frame.GraphCommand = command;
            }
        }
    }

    /// <summary>Rechecks exact dispatch after Host callbacks, before its native command can execute.</summary>
    internal void ValidateGraphDispatch(
        MySqlGraphSessionLease lease,
        DbCommand command,
        Guid commandId
    )
    {
        lease.ValidateNativeTransaction();

        if (!ReferenceEquals(command.Connection, lease.NativeConnection)
            || !ReferenceEquals(command.Transaction, lease.NativeTransaction))
        {
            throw Invalid("The actual Graph command was redirected from its native lease.");
        }

        Exception? rejection;

        lock (_gate)
        {
            if (_frame is not { } frame
                || !ReferenceEquals(frame.Scope.Lease, lease)
                || !IsGraphCommand(frame, command, commandId))
            {
                throw Invalid("The actual native command no longer belongs to its Graph dispatch.");
            }

            // WHY: Cleanup evidence deliberately outlives a poisoned forward frame. Its exact
            // native lease/address/command checks remain mandatory; it supplies no new permission.
            rejection = frame.GraphDispatchCleanup
                ? null
                : frame.Rejection;
        }

        GraphReadCleanup.Throw(rejection);
    }

    private static bool IsGraphCommand(
        FrameRegistration frame,
        DbCommand command,
        Guid commandId
    ) => frame.GraphDispatchDepth > 0
        && frame.GraphCommandId == commandId
        && ReferenceEquals(frame.GraphCommand, command);

    /// <summary>Retains EF-swallowed cleanup; actual Graph marker catches remain its sole owners.</summary>
    internal void TransactionFailed(
        DbTransaction transaction,
        string action,
        Exception failure
    )
    {
        MySqlGraphMutationBoundary? cleanup = null;
        var retire = false;

        lock (_gate)
        {
            if (!ReferenceEquals(transaction, Transaction))
            {
                return;
            }

            if (_frame is { } frame
                && ReferenceEquals(frame.Rejection, failure))
            {
                return;
            }

            if (_frame is { MarkerDepth: > 0 })
            {
                // WHY: The same Graph marker exception is already caught by MutationScope.
                // Recording its observer notification again would invent another cleanup cause.
                return;
            }

            if (_loan is not null
                && _frame is { } owner
                && action is "RollbackToSavepoint" or "ReleaseSavepoint")
            {
                cleanup = owner.Scope.Boundary;
                owner.Rejection ??= Invalid("EF savepoint cleanup invalidated the prepared graph child.");
            }
            else
            {
                retire = true;
            }
        }

        // WHY: An EF command failure can subsequently become DbUpdateException. The actual
        // executor/outer owner chooses that first primary; observers retain cleanup separately.
        cleanup?.RecordCleanup(failure);

        if (retire)
        {
            Retire();
        }
    }

    /// <summary>Invalidates unknown savepoint rollback without guessing a public event's missing marker name.</summary>
    internal void BeforeSavepointRollback()
    {
        lock (_gate)
        {
            if (_frame is { MarkerDepth: > 0 })
            {
                return;
            }

            if (_loan is not null
                && _frame is { } owner)
            {
                owner.Rejection ??= Invalid("An EF child savepoint rollback requires actual proof reconciliation.");

                return;
            }
        }

        Retire();
    }

    private void Validate(
        FrameRegistration registration
    )
    {
        registration.Scope.Lease.ValidateNativeTransaction();
        RequireNative(registration.Scope.Lease.NativeConnection, registration.Scope.Lease.NativeTransaction);
        Exception? rejection;

        lock (_gate)
        {
            RequireCurrent();

            if (!ReferenceEquals(_frame, registration))
            {
                throw Invalid("The native frame registration no longer belongs to this epoch.");
            }

            rejection = registration.Rejection;
        }

        GraphReadCleanup.Throw(rejection);
    }

    private EfLoan BeginEfChild(
        FrameRegistration registration,
        Participation participant
    )
    {
        participant.Validate();
        Validate(registration);
        var contextGate = registration.Scope.Lease.AcquireChildContext(participant.Rental);
        var loan = new EfLoan(this, participant.Key, contextGate);

        try
        {
            lock (_gate)
            {
                RequireCurrent();

                // WHY: A compatible completing wrapper can publish a sticky rejection while
                // the child rental is being validated outside this metadata lock. Publication
                // must recheck that exact fact before the loan becomes observable.
                GraphReadCleanup.Throw(registration.Rejection);

                if (!ReferenceEquals(_frame, registration)
                    || _loan is not null
                    || _participants?.Contains(participant.Key) is not true)
                {
                    throw Invalid("The admitted child cannot borrow this actual frame and rental.");
                }

                // WHY: The actual child producer can invoke Host code before successful command
                // logging runs. Record conservative effects before lending, independent of logging;
                // this is neither command admission nor proof that a write occurred.
                registration.Scope.Boundary.RecordPossibleEffect();
                _loan = loan;
            }

            return loan;
        }
        catch
        {
            contextGate?.Dispose();

            throw;
        }
    }

    private void EndEfChild(
        EfLoan loan
    )
    {
        lock (_gate)
        {
            if (ReferenceEquals(_loan, loan))
            {
                _loan = null;
            }
        }
    }

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private void Leave(
        object key
    )
    {
        EfLoan? loan = null;

        lock (_gate)
        {
            _participants?.Remove(key);

            if (_loan is { } current
                && ReferenceEquals(current.ParticipantKey, key))
            {
                loan = current;

                if (_frame is { } frame)
                {
                    frame.Rejection ??= Invalid("The admitted Host rental ended during its graph child.");
                }
            }
        }

        loan?.Dispose();
    }

    private void LeaveFrame(
        FrameRegistration registration
    )
    {
        EfLoan? loan = null;

        lock (_gate)
        {
            if (ReferenceEquals(_frame, registration))
            {
                _frame = null;
                loan = _loan;
            }
        }

        loan?.Dispose();
    }

    private void RequireNative(
        DbConnection connection,
        DbTransaction? transaction
    )
    {
        if (transaction is null
            || !Matches(connection, transaction))
        {
            Retire();

            throw Invalid("The original native connection, session, database or transaction changed.");
        }
    }

    private void RequireCurrent()
    {
        if (_retired)
        {
            throw Invalid("The native Host-proof epoch has been permanently retired.");
        }
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.SessionChanged, message);

    /// <summary>Starts a charged journal on this actual frame without creating a second transaction ledger.</summary>
    internal ProofOperation BeginProofOperation(
        FrameRegistration frame,
        GraphExecutionScope execution
    )
    {
        Validate(frame);

        if (!ObservedEfBirth
            || !frame.Scope.Execution.SharesExecution(execution))
        {
            throw Invalid("Host proof preparation requires this frame's actual early native authority.");
        }

        List<ProofProgress>? existing;
        long retained = 0;

        lock (_gate)
        {
            RequireCurrent();
            existing = _proofs;

            if (existing is not null)
            {
                // WHY: Count every retained owner with checked arithmetic before reserving the new proof operation.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < existing.Count; index++)
                {
                    retained = checked(retained + existing[index].RetainedCount);
                }
            }
        }

        // WHY: Charge the complete retained cohort on every consuming execution, not only its new
        // domains. Many small saves cannot bypass the effective simultaneous-state limit.
        return new ProofOperation(this, frame, execution, existing, retained);
    }

    /// <summary>Retains verified-progress values; it owns no context, update entry or execution lifetime.</summary>
    internal sealed class ProofProgress
    {
        private readonly List<Coverage> _coverage = [];

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object? _currentIncarnation;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object? _currentVersion;

        internal ProofProgress(
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            bool hasBaseline = true
        )
        {
            VersionOwner = version.Owner;
            IncarnationOwner = incarnation.Owner;
            VersionProperty = version.Property;
            IncarnationProperty = incarnation.Property;
            _currentVersion = version.Value;
            _currentIncarnation = incarnation.Value;
            HasBaseline = hasBaseline;
        }

        internal MySqlGraphHostProofStore.OwnerAddress VersionOwner { get; }
        internal MySqlGraphHostProofStore.OwnerAddress IncarnationOwner { get; }
        internal IProperty VersionProperty { get; }
        internal IProperty IncarnationProperty { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentVersion => Snapshot(VersionProperty, _currentVersion);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? CurrentIncarnation => Snapshot(IncarnationProperty, _currentIncarnation);
        internal bool Published { get; private set; }
        internal bool HasBaseline { get; }
        internal bool Retired { get; private set; }

        internal long RetainedCount => 3L
            + VersionOwner.Properties.Count
            + IncarnationOwner.Properties.Count
            + _coverage.Count;

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static object? Snapshot(
            IProperty property,
            object? value
        ) => GraphHostProofValueSnapshots.Snapshot(property, value);

        internal bool HasCoverage(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            var shape = definition.StorageShape
                ?? throw Invalid("A declared Host proof has no complete immutable storage shape.");

            return _coverage.Any(item => item.Definition == definition.Identity
                && item.Proof == proof.Name
                && item.Format == shape.Format
                && item.Document == shape.Document);
        }

        internal void AddCoverage(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            var shape = definition.StorageShape!;
            _coverage.Add(new Coverage(definition.Identity, proof.Name, shape.Format, shape.Document));
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal void Advance(
            object? version,
            object? incarnation,
            bool nativeSuccessorChanged
        )
        {
            _currentVersion = version;
            _currentIncarnation = incarnation;

            // WHY: Same-value SQL does not make the ordinary baseline own-write-visible.
            // Actual native token advancement does, including an advancing database trigger.
            Published |= nativeSuccessorChanged;
        }

        internal void Retire()
        {
            Retired = true;
            Published = true;
        }

        internal void Restore(
            BeforeImage image
        )
        {
            _currentVersion = image.Version;
            _currentIncarnation = image.Incarnation;
            Published = image.Published;
            Retired = image.Retired;
            _coverage.RemoveRange(image.CoverageCount, _coverage.Count - image.CoverageCount);
        }

        private sealed record Coverage(
            string Definition,
            string Proof,
            int Format,
            string Document
        );

        /// <summary>Journals one finite prefix while the real native frame owns its metadata mutation.</summary>
        internal sealed class BeforeImage
        {
            public BeforeImage(
                ProofProgress progress,
                bool added
            )
            {
                Progress = progress;
                Added = added;
                Version = progress.CurrentVersion;
                Incarnation = progress.CurrentIncarnation;
                Published = progress.Published;
                Retired = progress.Retired;
                CoverageCount = progress._coverage.Count;
            }

            internal ProofProgress Progress { get; }

            internal bool Added { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal object? Version { get; }

            // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
            // ADO.NET exchange them as object.
            internal object? Incarnation { get; }
            internal bool Published { get; }
            internal bool Retired { get; }
            internal int CoverageCount { get; }
        }
    }

    /// <summary>Owns a frame-local journal and budget reservations over this authority's scalar ledger.</summary>
    internal sealed class ProofOperation : IDisposable
    {
        private readonly List<ProofProgress.BeforeImage> _before = [];
        private readonly List<ProofProgress> _candidates;
        private readonly GraphExecutionScope _execution;
        private readonly FrameRegistration _frame;
        private readonly MySqlGraphHostProofAuthority _owner;
        private bool _disposed;
        private bool _finished;
        private long _reserved;

        internal ProofOperation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            GraphExecutionScope execution,
            List<ProofProgress>? existing,
            long retained
        )
        {
            _owner = owner;
            _frame = frame;
            _execution = execution;
            execution.Retain(retained);

            try
            {
                // WHY: This proof snapshot uses List's direct count-aware copy constructor.
                // ReSharper disable once UseCollectionExpression
                _candidates = existing is null
                    ? []
                    : new List<ProofProgress>(existing);

                _reserved = retained;
            }
            catch
            {
                execution.Release(retained);

                throw;
            }
        }

        internal IReadOnlyList<ProofProgress> Candidates => _candidates;

        /// <summary>Releases only this consuming execution's journal reservations.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (!_finished)
            {
                _owner.Retire();
            }

            _before.Clear();
            _candidates.Clear();
            var reserved = _reserved;
            _reserved = 0;
            _execution.Release(reserved);
        }

        /// <summary>Records current native proof values after their baseline comparison succeeds.</summary>
        internal ProofProgress Remember(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation
        )
        {
            Check();
            Reserve(7L + version.Owner.Properties.Count + incarnation.Owner.Properties.Count);
            var progress = new ProofProgress(version, incarnation);
            var before = new ProofProgress.BeforeImage(progress, added: true);
            progress.AddCoverage(definition, proof);

            // WHY: The reversible journal must own the entry before the native epoch publishes it.
            // An allocation failure cannot leave a ledger addition without its before-image.
            _before.Add(before);
            _candidates.Add(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                (_owner._proofs ??= []).Add(progress);
            }

            return progress;
        }

        /// <summary>
        /// Records a genuinely created selected owner without inventing an ordinary snapshot baseline.
        /// </summary>
        internal void RememberWithoutBaseline(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation
        )
        {
            Check();
            Reserve(7L + version.Owner.Properties.Count + incarnation.Owner.Properties.Count);
            var progress = new ProofProgress(version, incarnation, hasBaseline: false);
            var before = new ProofProgress.BeforeImage(progress, added: true);
            progress.AddCoverage(definition, proof);
            _before.Add(before);
            _candidates.Add(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                (_owner._proofs ??= []).Add(progress);
            }
        }

        /// <summary>Reuses compatible complete coverage, never reminting B from an own current stamp.</summary>
        internal void Use(
            ProofProgress progress,
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            Check();

            if (!_candidates.Contains(progress))
            {
                throw Invalid("A proof journal cannot consume another native authority's progress.");
            }

            Touch(progress);

            if (!progress.HasCoverage(definition, proof))
            {
                if (progress.Published)
                {
                    throw Invalid("An already touched native owner cannot acquire an unproved new coverage baseline.");
                }

                Reserve(1);
                progress.AddCoverage(definition, proof);
            }
        }

        /// <summary>Publishes only the real producer's verified native successor under the original B.</summary>
        internal void Advance(
            ProofProgress progress,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            bool nativeSuccessorChanged
        )
        {
            Check();
            Touch(progress);
            var nextVersion = version.Value;
            var nextIncarnation = incarnation.Value;

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                progress.Advance(nextVersion, nextIncarnation, nativeSuccessorChanged);
            }
        }

        /// <summary>Journals a producer-verified absent lifetime while retaining its rollback predecessor.</summary>
        internal void Retire(
            ProofProgress progress
        )
        {
            Check();
            Touch(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                progress.Retire();
            }
        }

        /// <summary>Seals actual progress only after the shared scope validated its native completion.</summary>
        internal void Complete(

            // WHY: Sealing requires this frame's own scope with a validated completion.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope scope
        )
        {
            if (!ReferenceEquals(scope, _frame.Scope)
                || !scope.Boundary.CompletionValidated)
            {
                throw Invalid("A proof journal requires its actual completed native boundary.");
            }

            _finished = true;
        }

        /// <summary>Restores the touched prefix after protected rollback and native liveness evidence.</summary>
        internal bool Restore(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            MySqlGraphMutationReconciliation protection
        )
        {
            witness.RequireFor(scope);

            if (!ReferenceEquals(scope, _frame.Scope)
                || !ReferenceEquals(boundary, scope.Boundary)
                || protection is not MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                || !witness.Active
                || witness.AddressFailure is not null
                || witness.Database != _owner._database
                || !boundary.FinalIdentityVerified
                || !boundary.CloseCompleted
                || boundary.CleanupFailures.Count != 0
                || (boundary.EffectsMayHaveDispatched && (!boundary.MarkerRolledBack || !boundary.MarkerReleased))
                || !_owner.Matches(scope.Lease.NativeConnection, scope.Lease.NativeTransaction!))
            {
                _owner.Retire();
                _finished = true;

                return false;
            }

            lock (_owner._gate)
            {
                if (_owner._retired)
                {
                    _finished = true;

                    return false;
                }

                for (var index = _before.Count - 1; index >= 0; index--)
                {
                    var before = _before[index];

                    if (before.Added)
                    {
                        _owner._proofs?.Remove(before.Progress);
                    }
                    else
                    {
                        before.Progress.Restore(before);
                    }
                }
            }

            _finished = true;

            return true;
        }

        private void Touch(
            ProofProgress progress
        )
        {
            if (_before.All(before => !ReferenceEquals(before.Progress, progress)))
            {
                Reserve(3);
                _before.Add(new ProofProgress.BeforeImage(progress, added: false));
            }
        }

        private void Reserve(
            long count
        )
        {
            _execution.Retain(count);
            _reserved = checked(_reserved + count);
        }

        private void Check()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.Validate(_frame);
            _execution.Checkpoint();
        }
    }

    /// <summary>Owns a rental-local opaque membership; disposing one handle never detaches another rental.</summary>
    internal sealed class Participation : IDisposable
    {
        private MySqlGraphHostProofAuthority? _owner;

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        internal Participation(
            MySqlGraphHostProofAuthority owner,
            object key,
            GraphContextRental rental
        )
        {
            _owner = owner;
            Key = key;
            Rental = rental;
        }

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        internal object Key { get; }
        internal GraphContextRental Rental { get; }

        /// <summary>Detaches this exact opaque membership once.</summary>
        public void Dispose() => Interlocked
            .Exchange(ref _owner, null)
            ?.Leave(Key);

        /// <summary>Validates only the actual rental membership and native epoch.</summary>
        internal void Validate()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(Participation));
            Rental.Validate();
            owner.RequireNative(owner._connection, owner.Transaction);

            lock (owner._gate)
            {
                owner.RequireCurrent();

                if (owner._participants?.Contains(Key) is not true)
                {
                    throw Invalid("This native rental participation has ended.");
                }
            }
        }
    }

    /// <summary>Observes the lifetime of one already owned mutation frame.</summary>
    internal sealed class FrameRegistration : IDisposable
    {
        private MySqlGraphHostProofAuthority? _owner;

        internal FrameRegistration(
            MySqlGraphHostProofAuthority owner,
            MySqlGraphMutationScope scope
        )
        {
            _owner = owner;
            Scope = scope;
        }

        internal MySqlGraphMutationScope Scope { get; }
        internal Exception? Rejection { get; set; }
        internal int MarkerDepth { get; set; }
        internal long MarkerVersion { get; private set; }
        internal int GraphDispatchDepth { get; set; }
        internal long GraphDispatchVersion { get; set; }
        internal bool GraphDispatchCleanup { get; set; }
        internal Guid GraphCommandId { get; set; }
        internal DbCommand? GraphCommand { get; set; }

        /// <summary>Ends only this exact frame after its native gates have been released.</summary>
        public void Dispose() => Interlocked
            .Exchange(ref _owner, null)
            ?.LeaveFrame(this);

        /// <summary>Checks the exact live epoch and existing frame before forward work.</summary>
        internal void Validate() => (_owner ?? throw new ObjectDisposedException(nameof(FrameRegistration)))
            .Validate(this);

        /// <summary>Lends the existing frame to an admitted rental while retaining its physical gate.</summary>
        internal EfLoan BeginEfChild(
            Participation participant
        ) => (_owner ?? throw new ObjectDisposedException(nameof(FrameRegistration))).BeginEfChild(this, participant);

        /// <summary>Marks an actual Graph-owned EF savepoint invocation, without guessing its SQL text.</summary>
        internal MarkerObservation ObserveMarker()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(FrameRegistration));

            lock (owner._gate)
            {
                if (!ReferenceEquals(owner._frame, this))
                {
                    throw Invalid("A different frame cannot observe this Graph-owned marker.");
                }

                if (MarkerDepth != 0)
                {
                    throw Invalid("Await the original Graph marker before beginning another marker invocation.");
                }

                MarkerVersion = checked(MarkerVersion + 1);
                MarkerDepth = 1;
            }

            return new MarkerObservation(owner, this, MarkerVersion);
        }
    }

    /// <summary>Owns one explicit EF child loan and, when needed, its separate context gate.</summary>
    internal sealed class EfLoan : IDisposable
    {
        private readonly IDisposable? _contextGate;
        private MySqlGraphHostProofAuthority? _owner;

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        internal EfLoan(
            MySqlGraphHostProofAuthority owner,
            object participantKey,
            IDisposable? contextGate
        )
        {
            _owner = owner;
            ParticipantKey = participantKey;
            _contextGate = contextGate;
        }

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        internal object ParticipantKey { get; }

        /// <summary>Ends the exact loan once; a stale handle cannot release a later loan's rental gate.</summary>
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);

            if (owner is null)
            {
                return;
            }

            owner.EndEfChild(this);
            _contextGate?.Dispose();
        }
    }

    /// <summary>Delimits one existing Graph-owned marker invocation without another heap owner.</summary>
    internal readonly struct MarkerObservation : IDisposable
    {
        private readonly MySqlGraphHostProofAuthority? _owner;
        private readonly FrameRegistration? _frame;
        private readonly long _version;

        internal MarkerObservation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            long version
        )
        {
            _owner = owner;
            _frame = frame;
            _version = version;
        }

        /// <summary>Ends only the still-current frame's marker observation.</summary>
        public void Dispose()
        {
            if (_owner is null
                || _frame is null)
            {
                return;
            }

            lock (_owner._gate)
            {
                if (ReferenceEquals(_owner._frame, _frame)
                    && _frame.MarkerVersion == _version)
                {
                    _frame.MarkerDepth = 0;
                }
            }
        }
    }

    /// <summary>Delimits one actual Graph dispatch; a stale copied observation cannot end a later command.</summary>
    internal readonly struct DispatchObservation : IDisposable
    {
        private readonly MySqlGraphHostProofAuthority? _owner;
        private readonly FrameRegistration? _frame;
        private readonly long _version;

        internal DispatchObservation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            long version
        )
        {
            _owner = owner;
            _frame = frame;
            _version = version;
        }

        /// <summary>Ends only the still-current frame's exact observed Graph dispatch.</summary>
        public void Dispose()
        {
            if (_owner is null
                || _frame is null)
            {
                return;
            }

            lock (_owner._gate)
            {
                if (ReferenceEquals(_owner._frame, _frame)
                    && _frame.GraphDispatchVersion == _version)
                {
                    _frame.GraphDispatchDepth = 0;
                    _frame.GraphCommand = null;
                    _frame.GraphCommandId = Guid.Empty;
                }
            }
        }
    }
}
