namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandExecutionObservation
{
    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    /// <summary>Marks entry before calling the original Executing callback.</summary>
    internal Callback BeforeExecuting(
        object decorator,
        DbCommand command,
        Guid commandId
    ) => BeforeCallback(decorator, command, commandId, executed: false);

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    /// <summary>Marks native completion before calling or awaiting the original Executed callback.</summary>
    internal Callback BeforeExecuted(
        object decorator,
        DbCommand command,
        Guid commandId
    ) => BeforeCallback(decorator, command, commandId, executed: true);

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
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
}
