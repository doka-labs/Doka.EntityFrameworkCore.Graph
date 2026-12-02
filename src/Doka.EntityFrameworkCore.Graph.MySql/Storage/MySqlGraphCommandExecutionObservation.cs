namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Distinguishes native execution from the Host callbacks sharing EF's execution catch.</summary>
/// <remarks>
/// This bounded state belongs to one actual held lease. Ambiguous or nested routes keep executing,
/// but supply no stronger origin claim. ADO-internal Host callbacks remain a separate trust boundary.
/// </remarks>
internal sealed partial class MySqlGraphCommandExecutionObservation
{
    private readonly MySqlGraphMutationBoundary? _boundary;

    private readonly Lock _gate;
    private readonly MySqlGraphSessionLease _lease;
    private bool _active;
    private bool _ambiguous;

    private bool _callbackActive;

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private object? _callbackOwner;
    private long _callbackVersion;

    private DbCommand? _command;

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private object? _commandDecorator;

    private Guid _commandId;

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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
                        _commandId = Guid.Empty;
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
