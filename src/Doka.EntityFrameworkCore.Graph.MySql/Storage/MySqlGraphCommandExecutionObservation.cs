namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains actual ADO execution-origin evidence without claiming server-packet provenance.</summary>
/// <remarks>No context, command payload or reusable forward permission is retained.</remarks>
internal sealed class MySqlGraphNativeCommandFailure
{
    private readonly MySqlConnection _connection;
    private readonly int _serverThread;
    private readonly DbTransaction? _transaction;

    private MySqlGraphNativeCommandFailure(
        MySqlGraphSessionLease lease,
        Guid commandId,
        Exception exception
    )
    {
        _connection = lease.NativeConnection;
        _transaction = lease.NativeTransaction;
        _serverThread = _connection.ServerThread;
        CommandId = commandId;
        Exception = exception;
    }

    /// <summary>Gets the unchanged exception raised within the observed actual ADO execution boundary.</summary>
    internal Exception Exception { get; }

    /// <summary>Gets EF's actual command identity for that execution.</summary>
    internal Guid CommandId { get; }

    /// <summary>
    /// Checks the same actual connection, transaction and native session before consuming this evidence.
    /// </summary>
    internal bool BelongsTo(
        MySqlGraphSessionLease lease
    ) => ReferenceEquals(_connection, lease.NativeConnection)
        && ReferenceEquals(_transaction, lease.NativeTransaction)
        && ReferenceEquals(_transaction, lease.Connection.CurrentTransaction?.GetDbTransaction())
        && (_transaction is null || ReferenceEquals(_transaction.Connection, _connection))
        && _connection.State is ConnectionState.Open
        && _connection.ServerThread == _serverThread;

    /// <summary>Constructs evidence only after the same-lease callback observer establishes execution origin.</summary>
    internal static MySqlGraphNativeCommandFailure? Capture(
        MySqlGraphSessionLease lease,
        Guid commandId,
        Exception exception
    )
    {
        if (lease.NativeConnection.State is not ConnectionState.Open)
        {
            return null;
        }

        try
        {
            return new MySqlGraphNativeCommandFailure(lease, commandId, exception);
        }
        catch (InvalidOperationException)
        {
            // WHY: An unavailable session supplies no stronger origin witness. Observation must
            // not replace the actual failure already being delivered to the original logger.
            return null;
        }
    }
}

/// <summary>Distinguishes native execution from the Host callbacks sharing EF's execution catch.</summary>
/// <remarks>
/// This bounded state belongs to one actual held lease. Ambiguous or nested routes keep executing,
/// but supply no stronger origin claim. ADO-internal Host callbacks remain a separate trust boundary.
/// </remarks>
internal sealed class MySqlGraphCommandExecutionObservation
{
    private readonly MySqlGraphMutationBoundary? _boundary;

    private readonly Lock _gate;
    private readonly MySqlGraphSessionLease _lease;
    private bool _active;
    private bool _ambiguous;
    private bool _callbackActive;
    private object? _callbackOwner;
    private long _callbackVersion;
    private DbCommand? _command;
    private object? _commandDecorator;
    private Guid _commandId;
    private object? _decisionDecorator;
    private Envelope _envelope;
    private bool? _logDecision;
    private MySqlGraphNativeCommandFailure? _metadataFailure;
    private DbCommand? _nativeNonQueryCommand;
    private Guid _nativeNonQueryCommandId;
    private int? _nativeNonQueryCount;
    private DbDataReader? _nativeReader;
    private long _pendingErrorCallback;
    private Task? _pendingErrorTask;
    private bool _readerExecuted;
    private Stage _stage;
    private List<Exception>? _typedCleanup;
    private DbCommand? _typedCreatedCommand;
    private Exception? _typedPropagation;
    private DbCommand? _typedReaderCommand;
    private DbDataReader? _typedReaderResult;
    private Exception? _typedRejectedCreation;
    private DbCommand? _typedSuppressedDisposal;
    private long _version;
    private MySqlGraphNativeCommandFailure? _workspaceFailure;

    public MySqlGraphCommandExecutionObservation(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary? boundary
    )
    {
        _lease = lease;
        _boundary = boundary;
        _gate = new Lock();
    }

    /// <summary>Gets whether the actual producer lifetime is still held.</summary>
    internal bool IsActive => Volatile.Read(ref _active);

    /// <summary>Requires callbacks only for a genuine point relation's authoritative EF shaping.</summary>
    internal bool RequiresTypedCallbacks => _active && !_ambiguous && _envelope.Purpose is Purpose.TypedRead;

    internal bool RequiresNativeCallbacks => _active
        && !_ambiguous
        && _envelope.Purpose is Purpose.TypedRead or Purpose.Workspace;

    internal bool TypedCleanupStarted { get; private set; }

    internal bool HasTypedReader => _active && _envelope.Purpose is Purpose.TypedRead && _typedReaderResult is not null;

    private bool HasOrdinaryEnvelope => _envelope.ExpectedSql is not null
        && _envelope.Purpose is Purpose.OrdinaryRead or Purpose.TypedRead;

    /// <summary>Begins only an actual Graph producer or explicitly lent EF child.</summary>
    /// <remarks>
    /// The sealed array transfers exclusive ownership from its builder; callers must not reuse or mutate it.
    /// Zero-length arrays may share the immutable empty instance. Provider value snapshots remain independent.
    /// </remarks>
    internal Producer Begin(
        Envelope envelope
    )
    {
        _lease.ValidateOwnership();

        lock (_gate)
        {
            if (_active)
            {
                // WHY: An opaque nested producer must not overwrite the outer callback's stage.
                _ambiguous = true;

                return default;
            }

            _version++;
            _active = true;
            _ambiguous = false;
            ResetProducerReferences();
            _envelope = envelope;

            return new Producer(this, _version);
        }
    }

    /// <summary>Revokes stronger evidence for a shared logger route that cannot be correlated exactly.</summary>
    internal void Invalidate()
    {
        lock (_gate)
        {
            _ambiguous = true;
        }
    }

    /// <summary>
    /// Releases command/callback references when the actual lease ends, including abandoned producers.
    /// </summary>
    internal void Retire()
    {
        lock (_gate)
        {
            _active = false;
            _version++;
            ResetProducerReferences();
        }
    }

    /// <summary>Rejects foreign parameters before EF adds its genuine mapped inputs.</summary>
    internal void ValidateTypedCreated(
        DbCommand command,
        DbCommandMethod method,
        CommandSource source
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return;
            }

            _envelope.Dependency!.Value.RequireCurrent();

            if (command is not MySqlCommand
                || !ReferenceEquals(command.Connection, _lease.NativeConnection)
                || command.Parameters.Count != 0
                || method is not DbCommandMethod.ExecuteReader
                || source is not CommandSource.LinqQuery)
            {
                throw TypedFailure("The native point projection requires its genuine empty EF command.");
            }

            _typedCreatedCommand = command;
        }
    }

    /// <summary>Seals EF's actual once-converted inputs before the Host's initialized callback.</summary>
    internal void CaptureTypedInitialized(
        DbCommand command,
        DbCommandMethod method,
        CommandSource source
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return;
            }

            _envelope.Dependency!.Value.RequireCurrent();

            if (!ReferenceEquals(_typedCreatedCommand, command)
                || !MatchesNative(command)
                || command.CommandType is not CommandType.Text
                || method is not DbCommandMethod.ExecuteReader
                || source is not CommandSource.LinqQuery)
            {
                throw TypedFailure("The native point projection lost its generated EF command identity.");
            }

            if (HasOrdinaryEnvelope)
            {
                ValidateProtectionCommand(command);

                return;
            }

            var parameters = command.Parameters.Count == 0
                ? Array.Empty<MySqlGraphNativeParameter>()
                : new MySqlGraphNativeParameter[command.Parameters.Count];

            for (var index = 0; index < parameters.Length; index++)
            {
                if (command.Parameters[index] is not MySqlParameter { Direction: ParameterDirection.Input } parameter
                    || !MySqlGraphNativeParameter.Supports(parameter.Value))
                {
                    throw TypedFailure("The native point projection requires its genuine bound scalar inputs.");
                }

                parameters[index] = MySqlGraphNativeParameter.CaptureNative(parameter);

                if (parameter.Value is byte[])
                {
                    // WHY: EF's native parameter clone shares the retained query template's mutable value.
                    // Keep the actual dispatch object, but detach its buffer before Host callbacks can mutate it.
                    parameter.Value = MySqlGraphNativeParameter.SnapshotNative(parameter.Value);
                }
            }

            _envelope = _envelope.SealTyped(command.CommandText, command.CommandTimeout, parameters);
        }
    }

    /// <summary>Closes only a Graph-rejected creation and records EF's exact unmatched open reference.</summary>
    internal Exception RejectTypedCreation(
        DbCommand command,
        Exception primary
    )
    {
        var failure = AppendTypedCleanup(primary, GraphReadCleanup.Capture(command, null));
        _typedRejectedCreation = failure;

        return failure;
    }

    /// <summary>Returns only genuine native data to EF while preserving the Host's cleanup owner.</summary>
    internal DbDataReader TypedReaderResult(
        DbCommand command,
        DbDataReader result
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return result;
            }

            ValidateProtectionCommand(command);

            if (_ambiguous
                || !_readerExecuted
                || _nativeReader is not MySqlDataReader native
                || _stage is not Stage.Completed
                || !HasOrdinaryEnvelope)
            {
                throw TypedFailure("The native point projection requires its original nonsuppressed reader.");
            }

            _typedReaderResult = ReferenceEquals(native, result)
                ? native
                : new MySqlGraphNativeReaderView(native, result, this);

            _typedReaderCommand = command;

            return _typedReaderResult;
        }
    }

    /// <summary>Closes a rejected transferred reader before the actual EF execution catch unwinds.</summary>
    internal async ValueTask<Exception> RejectTypedReaderAsync(
        DbDataReader? owner,
        Exception primary
    )
    {
        if (_envelope.Purpose is not Purpose.TypedRead
            || _envelope.Dependency is not { } relation)
        {
            return primary;
        }

        var original = _nativeReader;
        var failure = await MySqlGraphMutationCleanup
            .DisposeAsync(relation.Frame.Boundary, owner, primary)
            .ConfigureAwait(false);

        if (original is { IsClosed: false }
            && !ReferenceEquals(original, owner))
        {
            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(relation.Frame.Boundary, original, failure)
                .ConfigureAwait(false);
        }

        return failure ?? primary;
    }

    internal Exception RejectTypedReader(
        DbDataReader? owner,
        Exception primary
    )
    {
        var original = _nativeReader;
        var failure = AppendTypedCleanup(primary, GraphReadCleanup.Capture(owner, null));

        if (original is { IsClosed: false }
            && !ReferenceEquals(original, owner))
        {
            failure = AppendTypedCleanup(failure, GraphReadCleanup.Capture(original, null));
        }

        return failure;
    }

    private Exception AppendTypedCleanup(
        Exception primary,
        Exception? cleanup
    ) => true switch
    {
        _ when cleanup is null => primary,
        _ when _envelope.Purpose is Purpose.TypedRead && _envelope.Dependency is { } relation =>
            MySqlGraphMutationCleanup.Append(relation.Frame.Boundary, primary, cleanup),
        _ => GraphReadCleanup.Combine(primary, cleanup),
    };

    /// <summary>Retains cleanup errors in attempt order until the same EF producer finishes all owners.</summary>
    internal void RecordTypedCleanup(
        Exception failure
    )
    {
        lock (_gate)
        {
            if (!_active
                || _envelope.Purpose is not Purpose.TypedRead)
            {
                return;
            }

            if (failure is GraphBudgetExceededException budget)
            {
                budget.MarkCleanupOrigin();
            }

            (_typedCleanup ??= []).Add(failure);
        }
    }

    internal bool OwnsTypedReader(
        DbCommand command
    ) => HasTypedReader
        && ReferenceEquals(_typedReaderCommand, command);

    internal void ObserveTypedDisposal(
        DbCommand command,
        bool suppressed
    )
    {
        if (suppressed && OwnsTypedReader(command))
        {
            _typedSuppressedDisposal = command;
        }
    }

    internal void RecordTypedReadFailure(
        Exception failure
    )
    {
        lock (_gate)
        {
            if (!_active
                || _envelope.Purpose is not Purpose.TypedRead)
            {
                return;
            }

            (_typedCleanup ??= []).Add(failure);
            _typedPropagation = failure;
        }
    }

    internal void ThrowRecordedTypedFailure()
    {
        lock (_gate)
        {
            if (_typedCleanup is { Count: > 0 } failures)
            {
                _typedPropagation = failures[0];
                GraphReadCleanup.Throw(_typedPropagation);
            }
        }
    }

    private void RecordTypedIteration(
        long version,
        Exception failure
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _envelope.Purpose is Purpose.TypedRead)
            {
                RecordTypedCaught(failure);
            }
        }
    }

    private void RecordTypedCaught(
        Exception failure
    )
    {
        if (ReferenceEquals(_typedPropagation, failure))
        {
            _typedPropagation = null;
        }
        else
        {
            (_typedCleanup ??= []).Add(failure);
        }
    }

    private void BeginTypedCleanup(
        long version
    )
    {
        if (_active
            && _version == version
            && _envelope.Purpose is Purpose.TypedRead)
        {
            TypedCleanupStarted = true;
        }
    }

    private async ValueTask<Exception?> FinishTypedAsync(
        long version,
        Exception? primary,
        Exception? efCleanup
    )
    {
        if (!_active
            || _version != version
            || _envelope.Purpose is not Purpose.TypedRead
            || _envelope.Dependency is not { } relation)
        {
            return primary ?? TypedFailure("The native point projection lost its actual execution owner.");
        }

        var frame = relation.Frame;
        var incoming = primary;

        if (efCleanup is not null)
        {
            RecordTypedCaught(efCleanup);
        }

        if (_typedRejectedCreation is { } rejected
            && ReferenceEquals(primary, rejected))
        {
            _typedRejectedCreation = null;

            try
            {
                _lease.ValidateOwnership();
                await _lease
                    .Connection
                    .CloseAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                RecordTypedCleanup(cleanup);
            }
        }

        if (_typedReaderResult is MySqlGraphNativeReaderView view)
        {
            if (!view.CleanupAttempted
                && !ReferenceEquals(_typedSuppressedDisposal, _typedReaderCommand))
            {
                var cleanup = await GraphReadCleanup
                    .CaptureAsync(view, null)
                    .ConfigureAwait(false);

                if (cleanup is not null)
                {
                    RecordTypedCaught(cleanup);
                }
            }
            else if (view.CleanupPending)
            {
                var cleanup = await view
                    .AwaitCleanupAsync()
                    .ConfigureAwait(false);

                if (cleanup is not null
                    && !ReferenceEquals(cleanup, primary))
                {
                    RecordTypedCaught(cleanup);
                }
            }

            if (!view.CleanupAttempted
                && _nativeReader is { IsClosed: false } suppressedOriginal)
            {
                var cleanup = await GraphReadCleanup
                    .CaptureAsync(suppressedOriginal, null)
                    .ConfigureAwait(false);

                if (cleanup is not null)
                {
                    RecordTypedCaught(cleanup);
                }
            }
        }
        else if (_nativeReader is { IsClosed: false } original)
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(original, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                RecordTypedCaught(cleanup);
            }
        }

        primary = null;

        if (_typedCleanup is { } failures)
        {
            _typedCleanup = null;

            // WHY: Merge the detached typed cleanup failures in order before falling back to the incoming exception.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var cleanupIndex = 0; cleanupIndex < failures.Count; cleanupIndex++)
            {
                var cleanup = failures[cleanupIndex];

                primary = MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
            }
        }

        primary ??= incoming;

        if (primary is null
            && (_ambiguous
                || _callbackActive
                || _typedReaderResult is null
                || _nativeReader is not { IsClosed: true }
                || !_readerExecuted
                || _stage is not Stage.Completed))
        {
            primary = TypedFailure("The native point projection did not finish its original reader and cleanup.");
        }

        return primary;
    }

    private static GraphQueryException TypedFailure(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    /// <summary>Retains the original logger's decision without resetting a bound outer callback stage.</summary>
    internal void ShouldLog(
        object decorator,
        bool decision
    )
    {
        lock (_gate)
        {
            SettlePendingError();

            if (_active)
            {
                // WHY: ShouldLog has no command argument. A foreign/nested decision can never erase
                // CallbackExecuting or NativeCompleted and promote that outer Host exception.
                if (!_callbackActive
                    && _stage is Stage.Completed)
                {
                    // WHY: EF can reuse a command and default id across a successful no-event
                    // execution. Only proven successful callback completion permits this reset.
                    if (_envelope.Purpose is Purpose.TypedRead or Purpose.Workspace)
                    {
                        _ambiguous = true;
                    }
                    else
                    {
                        _command = null;
                        _commandDecorator = null;
                        _commandId = default;
                        _stage = Stage.Unknown;
                        _nativeReader = null;
                        _readerExecuted = false;
                    }
                }

                _logDecision = decision;
                _decisionDecorator = decorator;
            }
        }
    }

    /// <summary>Marks entry before calling the original Executing callback.</summary>
    internal Callback BeforeExecuting(
        object decorator,
        DbCommand command,
        Guid commandId
    ) => BeforeCallback(decorator, command, commandId, executed: false);

    /// <summary>Marks native completion before calling or awaiting the original Executed callback.</summary>
    internal Callback BeforeExecuted(
        object decorator,
        DbCommand command,
        Guid commandId
    ) => BeforeCallback(decorator, command, commandId, executed: true);

    /// <summary>Retains only the actual nonsuppressed native result before Host replacement callbacks.</summary>
    internal Callback BeforeReaderExecuted(
        object decorator,
        DbCommand command,
        Guid commandId,
        DbDataReader methodResult
    )
    {
        lock (_gate)
        {
            if (_active
                && (!_envelope.Cleanup || _envelope.Purpose is Purpose.MetadataRead)
                && !_ambiguous
                && !_callbackActive
                && _stage is Stage.Ready
                && ReferenceEquals(_command, command)
                && _commandId == commandId
                && ReferenceEquals(_commandDecorator, decorator)
                && MatchesNative(command)
                && methodResult is MySqlDataReader)
            {
                // WHY: Executed is also raised for a suppressed result. The prior Ready stage
                // and original native reader must both survive before any Host replacement.
                _nativeReader = methodResult;
                _readerExecuted = true;
            }
        }

        return BeforeExecuted(decorator, command, commandId);
    }

    /// <summary>Captures original native scratch completion before Host suppression or result replacement.</summary>
    internal Callback BeforeNonQueryExecuted(
        object decorator,
        DbCommand command,
        Guid commandId,
        int methodResult
    )
    {
        lock (_gate)
        {
            if (_active
                && _envelope.Purpose is Purpose.Workspace
                && !_ambiguous
                && !_callbackActive
                && _stage is Stage.Ready
                && ReferenceEquals(_command, command)
                && _commandId == commandId
                && ReferenceEquals(_commandDecorator, decorator)
                && MatchesNative(command))
            {
                _lease.ValidateNativeTransaction();
                ValidateProtectionCommand(command);
                _nativeNonQueryCount = methodResult;
                _nativeNonQueryCommand = command;
                _nativeNonQueryCommandId = commandId;
            }
        }

        return BeforeExecuted(decorator, command, commandId);
    }

    /// <summary>Protects opaque Error/Canceled callbacks after actual fault capture.</summary>
    internal Callback BeforeError(
        object decorator,
        DbCommand command,
        Guid commandId
    )
    {
        if (!MatchesNative(command))
        {
            return default;
        }

        return BeginCallback(decorator, command, commandId, Stage.CallbackError);
    }

    /// <summary>Protects the original creation callbacks that run before EF's execution catch.</summary>
    internal Callback BeforeCreation(
        object decorator,
        IRelationalConnection connection,
        DbCommand? command,
        Guid commandId
    )
    {
        if (!ReferenceEquals(connection.DbConnection, _lease.NativeConnection)
            || !ReferenceEquals(connection.CurrentTransaction?.GetDbTransaction(), _lease.NativeTransaction))
        {
            return default;
        }

        lock (_gate)
        {
            if (_active
                && _envelope.Purpose is Purpose.TypedRead
                && HasOrdinaryEnvelope
                && (command is null || !ReferenceEquals(command, _typedCreatedCommand)))
            {
                _ambiguous = true;
            }
        }

        return BeginCallback(decorator, command, commandId, Stage.CallbackCreating);
    }

    private Callback BeforeCallback(
        object decorator,
        DbCommand command,
        Guid commandId,
        bool executed
    )
    {
        if (!MatchesNative(command))
        {
            return default;
        }

        return BeginCallback(
            decorator,
            command,
            commandId,
            executed
                ? Stage.NativeCompleted
                : Stage.CallbackExecuting);
    }

    private Callback BeginCallback(
        object decorator,
        DbCommand? command,
        Guid commandId,
        Stage stage
    )
    {
        lock (_gate)
        {
            SettlePendingError();

            if (!_active || _ambiguous)
            {
                return default;
            }

            if (_callbackActive)
            {
                if (ReferenceEquals(_command, command)
                    && _commandId == commandId
                    && !ReferenceEquals(_callbackOwner, decorator))
                {
                    // WHY: Two preserving adapters may forward the same observer and callback.
                    // Only the outer callback can publish Ready after its own validation succeeds.
                    return default;
                }

                _ambiguous = true;

                return default;
            }

            _command = command;
            _commandId = commandId;
            _commandDecorator = decorator;
            _callbackOwner = decorator;
            _callbackActive = true;
            _callbackVersion++;
            _stage = stage;

            if (stage is Stage.CallbackExecuting)
            {
                _nativeReader = null;
                _readerExecuted = false;
            }

            return new Callback(this, _version, _callbackVersion, stage);
        }
    }

    /// <summary>Records an opted-in native failure before the original Error callback can replace it.</summary>
    internal void ObserveFault(
        object decorator,
        DbCommand command,
        Guid commandId,
        Exception? exception
    )
    {
        if ((_boundary is null && _envelope.Purpose is not (Purpose.Workspace or Purpose.MetadataRead))
            || exception is null
            || !MatchesNative(command))
        {
            return;
        }

        lock (_gate)
        {
            SettlePendingError();

            // WHY: A recursive pattern copies the multi-field Envelope into a local (verified Release IL);
            // direct field-backed getters preserve the short-circuit check without that copy.
            // ReSharper disable once MergeIntoPattern
            if (!_active
                || (_envelope.Cleanup && _envelope.Purpose is not Purpose.MetadataRead)
                || _ambiguous
                || _callbackActive)
            {
                return;
            }

            var bound = ReferenceEquals(_command, command) && _commandId == commandId;
            var qualified = bound
                ? _stage is Stage.Ready && ReferenceEquals(_commandDecorator, decorator)
                : _logDecision is false && ReferenceEquals(_decisionDecorator, decorator);

            if (!qualified)
            {
                return;
            }

            // WHY: EF's false logging branch contains only native Execute*. A true branch is
            // qualified only between successful, nonsuppressed Executing and entry to Executed.
            // This establishes ADO-call origin, not the origin of callbacks inside the driver.
            var evidence = MySqlGraphNativeCommandFailure.Capture(_lease, commandId, exception);

            if (evidence is null)
            {
                _ambiguous = true;

                return;
            }

            if (_envelope.Purpose is Purpose.Workspace)
            {
                _workspaceFailure = evidence;
            }

            if (_envelope.Purpose is Purpose.MetadataRead)
            {
                _metadataFailure = evidence;
            }

            if (!_envelope.Cleanup)
            {
                _boundary?.RecordNativeCommandFailure(evidence);
            }

            _command = command;
            _commandId = commandId;
            _stage = Stage.Failed;
            _logDecision = null;
        }
    }

    private bool MatchesNative(
        DbCommand command
    ) => command is MySqlCommand native
        && _lease.NativeConnection.State is ConnectionState.Open
        && ReferenceEquals(native.Connection, _lease.NativeConnection)
        && ReferenceEquals(native.Transaction, _lease.NativeTransaction);

    /// <summary>Rechecks borrowed workspace inputs after final Host callbacks and before actual effects.</summary>
    internal void ValidateWorkspaceInputs()
    {
        lock (_gate)
        {
            if (_active && _envelope.Purpose is Purpose.Workspace)
            {
                _envelope
                    .Dependency
                    .GetValueOrDefault()
                    .RequireCurrent();
            }
        }
    }

    /// <summary>Requires the selected purpose's exact sealed command after final Host callbacks.</summary>
    internal void ValidateProtectionCommand(
        DbCommand command
    )
    {
        lock (_gate)
        {
            if (_active && !_ambiguous)
            {
                _envelope.SourceOwner?.RequireDependency();
                _envelope.SourceOwner?.RequireSourceColumns();
                _envelope.PointOwner?.RequireCurrent();

                if (_envelope.Purpose is Purpose.TypedRead)
                {
                    _envelope.Dependency!.Value.RequireCurrent();
                }
            }

            if (_active
                && _envelope.ExpectedSql is { } expected
                && (!MatchesNative(command)
                    || !StringComparer.Ordinal.Equals(expected, command.CommandText)
                    || !MatchesOrdinaryEnvelope(command)))
            {
                throw EnvelopeFailure(parameters: false);
            }

            if (_active && !MatchesReadParameters(command))
            {
                throw EnvelopeFailure(parameters: true);
            }
        }
    }

    private Exception EnvelopeFailure(
        bool parameters
    )
    {
        var message = (_envelope.Purpose, parameters) switch
        {
            (Purpose.TypedRead, false) => "The typed point command differs from its closed prepared native envelope.",
            (Purpose.TypedRead, true) => "The typed point parameters changed before dispatch.",
            (Purpose.Workspace, false) => "The scratch command differs from its sealed native envelope.",
            (Purpose.Workspace, true) => "The scratch command inputs changed before dispatch.",
            (Purpose.OrdinaryRead, false) =>
                "The ordinary source command differs from its closed prepared native envelope.",
            (Purpose.OrdinaryRead, true) => "The prepared ordinary source inputs changed before dispatch.",
            (Purpose.MetadataRead, false) => "The native metadata command differs from its authoritative catalog read.",
            (Purpose.MetadataRead, true) => "The authoritative native metadata parameters changed before dispatch.",
            (_, false) => "The native protection command differs from its qualified table read.",
            (_, true) => "The native protection parameters changed before dispatch.",
        };

        // WHY: Ordinary/catalog qualification failures remain query failures; native mutation
        // protection, typed shaping and workspace failures keep their existing mutation classification.
        return _envelope.Purpose is Purpose.OrdinaryRead or Purpose.MetadataRead
            ? new GraphQueryException(GraphQueryFailureReason.QualificationUndetermined, message)
            : new GraphMutationRejectedException(GraphMutationRejectionReason.StateInvariantViolation, message);
    }

    private bool MatchesReadParameters(
        DbCommand command
    )
    {
        if (_envelope.Parameters is not { } parameters)
        {
            return true;
        }

        if (command.Parameters.Count != parameters.Length)
        {
            return false;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            if (!parameters[index]
                .Matches(command.Parameters[index]))
            {
                return false;
            }
        }

        return true;
    }

    private void CompleteExecuting(
        long version,
        long callbackVersion,
        bool suppressed
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _callbackActive
                && _callbackVersion == callbackVersion)
            {
                if (!suppressed
                    && _command is { } command)
                {
                    ValidateProtectionCommand(command);
                }

                _stage = suppressed
                    ? Stage.Suppressed
                    : Stage.Ready;
            }
        }
    }

    private void CompleteCreation(
        long version,
        long callbackVersion
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _callbackActive
                && _callbackVersion == callbackVersion)
            {
                _stage = Stage.Unknown;
                _command = null;
                _commandId = default;
                _commandDecorator = null;
            }
        }
    }

    private void CompleteCallback(
        long version,
        long callbackVersion,
        Stage expected
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _callbackActive
                && _callbackVersion == callbackVersion
                && _stage == expected)
            {
                _stage = Stage.Completed;
            }
        }
    }

    private void EndCallback(
        long version,
        long callbackVersion
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _callbackActive
                && _callbackVersion == callbackVersion)
            {
                // WHY: Keep the callback's last stage through exception unwinding until Error
                // observes it; ending an await is not evidence that native execution took place.
                _callbackActive = false;
                _callbackOwner = null;
            }
        }
    }

    private void HoldErrorCallback(
        long version,
        long callbackVersion,
        Task pending
    )
    {
        lock (_gate)
        {
            if (!_active
                || _version != version
                || !_callbackActive
                || _callbackVersion != callbackVersion)
            {
                return;
            }

            if (pending.IsCompleted)
            {
                if (pending.IsCompletedSuccessfully)
                {
                    _stage = Stage.Completed;
                }

                _callbackActive = false;
                _callbackOwner = null;

                return;
            }

            // WHY: Retaining the actual Task until completion preserves its identity and keeps
            // pending Host cleanup opaque, without a continuation or an async wrapper allocation.
            _pendingErrorTask = pending;
            _pendingErrorCallback = callbackVersion;
        }
    }

    private void SettlePendingError()
    {
        if (_pendingErrorTask is not { IsCompleted: true })
        {
            return;
        }

        var succeeded = _pendingErrorTask.IsCompletedSuccessfully;
        _pendingErrorTask = null;

        if (_callbackActive && _callbackVersion == _pendingErrorCallback)
        {
            if (succeeded)
            {
                _stage = Stage.Completed;
            }

            _callbackActive = false;
            _callbackOwner = null;
        }
    }

    private void End(
        long version
    )
    {
        lock (_gate)
        {
            if (!_active
                || _version != version)
            {
                return;
            }

            _active = false;
            ResetProducerReferences();
        }
    }

    /// <summary>Releases one producer's command, callback and witness references under its private gate.</summary>
    /// <remarks>Token versions and active/ambiguity decisions belong to Begin, End and Retire.</remarks>
    private void ResetProducerReferences()
    {
        _envelope = default;
        _command = null;
        _commandId = default;
        _commandDecorator = null;
        _callbackOwner = null;
        _callbackActive = false;
        _logDecision = null;
        _decisionDecorator = null;
        _stage = Stage.Unknown;
        _pendingErrorTask = null;
        _nativeReader = null;
        _readerExecuted = false;
        _nativeNonQueryCount = null;
        _nativeNonQueryCommand = null;
        _nativeNonQueryCommandId = default;
        _workspaceFailure = null;
        _metadataFailure = null;
        _typedCreatedCommand = null;
        _typedReaderResult = null;
        _typedRejectedCreation = null;
        _typedCleanup = null;
        _typedPropagation = null;
        TypedCleanupStarted = false;
        _typedReaderCommand = null;
        _typedSuppressedDisposal = null;
    }

    private MySqlDataReader? SuccessfulNativeReader(
        long version,
        DbCommand command,
        DbDataReader reader
    )
    {
        lock (_gate)
        {
            // WHY: A recursive pattern copies the multi-field Envelope into a local (verified Release IL);
            // direct field-backed getters preserve the short-circuit check without that copy.
            // ReSharper disable once MergeIntoPattern
            if (!_active
                || _version != version
                || (_envelope.Cleanup && _envelope.Purpose is not Purpose.MetadataRead)
                || _ambiguous
                || _callbackActive)
            {
                return null;
            }

            if (!MatchesNative(command)
                || !MatchesReadParameters(command)
                || !MatchesOrdinaryEnvelope(command)
                || (_envelope.ExpectedSql is { } expected
                    && !StringComparer.Ordinal.Equals(expected, command.CommandText)))
            {
                return null;
            }

            // WHY: With logging disabled EF calls ADO directly and has no interception result.
            // Logged execution retains the original native reader before Host wrapping. Only
            // closure of that actual reader can later complete the protection receipt.
            return true switch
            {
                _ when _logDecision is false && _stage is Stage.Unknown => reader as MySqlDataReader,
                _ when _readerExecuted && _stage is Stage.Completed => _nativeReader as MySqlDataReader,
                _ => null,
            };
        }
    }

    private int? SuccessfulNativeNonQueryCount(
        long version
    )
    {
        lock (_gate)
        {
            SettlePendingError();

            if (!_active
                || _version != version
                || _envelope.Purpose is not Purpose.Workspace
                || _ambiguous
                || _callbackActive
                || _nativeNonQueryCount is null
                || _nativeNonQueryCommand is null
                || !ReferenceEquals(_command, _nativeNonQueryCommand)
                || _commandId != _nativeNonQueryCommandId)
            {
                return null;
            }

            // WHY: EF has already disposed its command and cleared parameters. The exact
            // envelope was sealed before ADO and checked again before the Host saw this count.
            _lease.ValidateNativeTransaction();

            return _nativeNonQueryCount;
        }
    }

    private MySqlGraphNativeCommandFailure? OriginalWorkspaceFailure(
        long version
    )
    {
        lock (_gate)
        {
            SettlePendingError();

            if (!_active
                || _version != version
                || _envelope.Cleanup
                || _envelope.Purpose is not Purpose.Workspace
                || _ambiguous
                || _callbackActive)
            {
                return null;
            }

            // WHY: This retains ADO-call origin before Host error replacement, not server-packet provenance.
            return _workspaceFailure is { } failure && failure.BelongsTo(_lease)
                ? failure
                : null;
        }
    }

    private MySqlGraphNativeCommandFailure? OriginalMetadataFailure(
        long version
    )
    {
        lock (_gate)
        {
            SettlePendingError();

            if (!_active
                || _version != version
                || _envelope.Purpose is not Purpose.MetadataRead
                || _ambiguous
                || _callbackActive)
            {
                return null;
            }

            return _metadataFailure is { } failure && failure.BelongsTo(_lease)
                ? failure
                : null;
        }
    }

    private bool MatchesOrdinaryEnvelope(
        DbCommand command
    ) => !HasOrdinaryEnvelope
        || (command.CommandType is CommandType.Text && command.CommandTimeout == _envelope.Timeout);

    private object CaptureProtectionInput(
        long version,
        DbCommand command,
        DbDataReader reader,
        string name,
        RelationalTypeMapping mapping
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is Purpose.ProtectionRead
                && SuccessfulNativeReader(version, command, reader) is not null
                && _envelope.Parameters is { } parameters)
            {
                for (var index = 0; index < parameters.Length; index++)
                {
                    if (parameters[index]
                        .HasName(name))
                    {
                        var retained = parameters[index]
                            .RetainValue(mapping);

                        if (SuccessfulNativeReader(version, command, reader) is not null)
                        {
                            return retained;
                        }

                        break;
                    }
                }
            }

            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native prefix requires its exact successful sealed input.");
        }
    }

    /// <summary>Enumerates the actual native producers; one producer selects exactly one purpose.</summary>
    internal enum Purpose : byte
    {
        Command,
        ProtectionRead,
        MetadataRead,
        OrdinaryRead,
        TypedRead,
        Workspace,
    }

    /// <summary>Holds the single closed command envelope and its existing borrowed dependencies.</summary>
    /// <remarks>Parameter snapshots transfer exclusively from their builder to this producer.</remarks>
    internal readonly struct Envelope
    {
        private Envelope(
            Purpose purpose,
            bool cleanup,
            string? sql,
            MySqlGraphNativeParameter[]? parameters,
            int? timeout = null,
            MySqlGraphNativeReadDependency? dependency = null,
            MySqlGraphDirectQuery? sourceOwner = null,
            MySqlGraphDirectQuery.PointRelation? pointOwner = null
        )
        {
            Purpose = purpose;
            Cleanup = cleanup;
            ExpectedSql = sql;
            Parameters = parameters;
            Timeout = timeout;
            Dependency = dependency;
            SourceOwner = sourceOwner;
            PointOwner = pointOwner;
        }

        internal Purpose Purpose { get; }
        internal bool Cleanup { get; }
        internal string? ExpectedSql { get; }
        internal MySqlGraphNativeParameter[]? Parameters { get; }
        internal int? Timeout { get; }
        internal MySqlGraphNativeReadDependency? Dependency { get; }
        internal MySqlGraphDirectQuery? SourceOwner { get; }
        internal MySqlGraphDirectQuery.PointRelation? PointOwner { get; }

        internal static Envelope Command(
            bool cleanup
        )
            => new(Purpose.Command, cleanup, null, null);

        internal static Envelope Protection(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[]? parameters
        )
            => new(Purpose.ProtectionRead, cleanup, sql, parameters);

        internal static Envelope Metadata(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[] parameters
        )
            => new(Purpose.MetadataRead, cleanup, sql, parameters);

        internal static Envelope Workspace(
            bool cleanup,
            string sql,
            MySqlGraphNativeParameter[] parameters,
            MySqlGraphNativeReadDependency inputs
        )
            => new(Purpose.Workspace, cleanup, sql, parameters, dependency: inputs);

        internal static Envelope Ordinary(
            string sql,
            int timeout,
            MySqlGraphNativeParameter[] parameters,
            MySqlGraphDirectQuery? source,
            MySqlGraphDirectQuery.PointRelation? point
        )
            => new(
                Purpose.OrdinaryRead,
                false,
                sql,
                parameters,
                timeout,
                sourceOwner: source,
                pointOwner: point);

        internal static Envelope Typed(
            MySqlGraphNativeReadDependency dependency
        )
            => new(Purpose.TypedRead, false, null, null, dependency: dependency);

        internal Envelope SealTyped(
            string sql,
            int timeout,
            MySqlGraphNativeParameter[] parameters
        )
            => Purpose is Purpose.TypedRead
                ? new Envelope(Purpose.TypedRead, Cleanup, sql, parameters, timeout, Dependency)
                : throw TypedFailure("Only a typed producer can seal its actual initialized EF command.");
    }

    /// <summary>Owns one actual producer lifetime without allocating a command wrapper.</summary>
    internal readonly struct Producer : IDisposable
    {
        private readonly MySqlGraphCommandExecutionObservation? _owner;
        private readonly long _version;

        internal Producer(
            MySqlGraphCommandExecutionObservation owner,
            long version
        )
        {
            _owner = owner;
            _version = version;
        }

        /// <summary>Checks successful native reader provenance before this actual producer ends.</summary>
        internal MySqlDataReader? SuccessfulNativeReader(
            DbCommand command,
            DbDataReader reader
        ) => _owner?.SuccessfulNativeReader(_version, command, reader);

        /// <summary>Gets only this producer's original nonsuppressed native scratch completion.</summary>
        internal int? SuccessfulNativeNonQueryCount() => _owner?.SuccessfulNativeNonQueryCount(_version);

        /// <summary>Lends the same workspace's original ADO failure without server-outcome proof.</summary>
        internal MySqlGraphNativeCommandFailure? OriginalWorkspaceFailure() => _owner?.OriginalWorkspaceFailure(
            _version);

        /// <summary>Lends only the sealed metadata producer's original actual ADO failure.</summary>
        internal MySqlGraphNativeCommandFailure? OriginalMetadataFailure() => _owner?.OriginalMetadataFailure(_version);

        /// <summary>Finishes only this actual typed point reader, preserving ordered cleanup failures.</summary>
        internal ValueTask<Exception?> FinishTypedAsync(
            Exception? primary,
            Exception? efCleanup
        ) => _owner is { } owner
            ? owner.FinishTypedAsync(_version, primary, efCleanup)
            : ValueTask.FromResult<Exception?>(
                primary
                ?? TypedFailure("The native point projection has no actual execution owner."));

        internal void RecordTypedIteration(
            Exception primary
        ) => _owner?.RecordTypedIteration(_version, primary);

        internal void BeginTypedCleanup() => _owner?.BeginTypedCleanup(_version);

        /// <summary>Copies one genuine sealed operand without sharing the observer's array or mutable value.</summary>
        internal object CaptureProtectionInput(
            DbCommand command,
            DbDataReader reader,
            string name,
            RelationalTypeMapping mapping
        ) => _owner?.CaptureProtectionInput(_version, command, reader, name, mapping)
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native prefix has no successful owning input observation.");

        /// <inheritdoc />
        public void Dispose() => _owner?.End(_version);
    }

    /// <summary>Keeps callback provenance across suspended Host work and idempotent unwinding.</summary>
    internal readonly struct Callback : IDisposable
    {
        private readonly MySqlGraphCommandExecutionObservation? _owner;
        private readonly long _version;
        private readonly long _callbackVersion;
        private readonly Stage _stage;

        internal Callback(
            MySqlGraphCommandExecutionObservation owner,
            long version,
            long callbackVersion,
            Stage stage
        )
        {
            _owner = owner;
            _version = version;
            _callbackVersion = callbackVersion;
            _stage = stage;
        }

        /// <summary>Publishes readiness only after the complete original callback and outer guards succeed.</summary>
        internal void CompleteExecuting(
            bool suppressed
        )
        {
            if (_stage is Stage.CallbackExecuting)
            {
                _owner?.CompleteExecuting(_version, _callbackVersion, suppressed);
            }
        }

        /// <summary>
        /// Ends successful complete creation without inventing an execution or discarding its decision.
        /// </summary>
        internal void CompleteCreation()
        {
            if (_stage is Stage.CallbackCreating)
            {
                _owner?.CompleteCreation(_version, _callbackVersion);
            }
        }

        /// <summary>Allows a later command only after the entire original Executed callback succeeded.</summary>
        internal void CompleteExecuted()
        {
            if (_stage is Stage.NativeCompleted)
            {
                _owner?.CompleteCallback(_version, _callbackVersion, Stage.NativeCompleted);
            }
        }

        /// <summary>Settles a synchronous original Error/Canceled callback after successful return.</summary>
        internal void CompleteError()
        {
            if (_stage is Stage.CallbackError)
            {
                _owner?.CompleteCallback(_version, _callbackVersion, Stage.CallbackError);
            }
        }

        /// <summary>Retains a pending original Error/Canceled Task without replacing it.</summary>
        internal void HoldErrorTask(
            Task pending
        ) => _owner?.HoldErrorCallback(_version, _callbackVersion, pending);

        /// <inheritdoc />
        public void Dispose() => _owner?.EndCallback(_version, _callbackVersion);
    }

    /// <summary>Separates Host callback stages from the actual ADO execution interval.</summary>
    internal enum Stage : byte
    {
        Unknown,
        CallbackCreating,
        CallbackError,
        CallbackExecuting,
        Ready,
        Suppressed,
        NativeCompleted,
        Completed,
        Failed,
    }
}
