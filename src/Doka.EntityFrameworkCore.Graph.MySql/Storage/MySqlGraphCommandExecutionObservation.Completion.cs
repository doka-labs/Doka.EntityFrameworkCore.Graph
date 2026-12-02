namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandExecutionObservation
{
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
                _commandId = Guid.Empty;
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
        _commandId = Guid.Empty;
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
        _nativeNonQueryCommandId = Guid.Empty;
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
}
