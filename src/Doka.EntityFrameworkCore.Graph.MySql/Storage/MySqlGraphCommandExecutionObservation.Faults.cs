namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandExecutionObservation
{
    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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
}
