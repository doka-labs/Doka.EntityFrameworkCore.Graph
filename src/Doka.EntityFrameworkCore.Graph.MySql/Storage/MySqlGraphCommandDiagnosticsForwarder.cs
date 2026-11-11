namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Forwards the complete native logger contract, preserving logging, results and async ownership.</summary>
internal abstract class MySqlGraphCommandDiagnosticsForwarder : GraphRelationalCommandDiagnosticsForwarder
{
    /// <summary>Gets the actual original logger selected by this preserving adapter.</summary>
    protected abstract override IRelationalCommandDiagnosticsLogger Inner { get; }

    /// <summary>Gets only an explicitly lent actual producer; ordinary forwarding has no observer.</summary>
    protected virtual MySqlGraphCommandExecutionObservation? ExecutionObservation => null;

    /// <summary>Gets only an actual lease currently lending optional index-reader parameter preparation.</summary>
    protected virtual MySqlGraphSessionLease? NodeIndexReadPreparationLease => null;

    /// <summary>Routes actual fault evidence before the unchanged original Error/Canceled callbacks.</summary>
    protected virtual void BeforeFault(
        DbCommand command,
        Guid commandId,
        Exception? exception
    ) { }

    /// <summary>Binds only creation identity; callback sequencing remains with this forwarder.</summary>
    protected virtual void BindCreation(
        Guid commandId,
        DbCommand? command
    ) { }

    /// <summary>Binds the actual command immediately before invoking the original executing callback.</summary>
    protected virtual void BindBeforeDispatch(
        DbCommand command,
        Guid commandId
    ) { }

    /// <summary>Checks lease-specific authority only after the original callback has settled.</summary>
    protected virtual void ValidateDispatch(
        DbCommand command,
        Guid commandId
    ) { }

    /// <summary>Rejects only a transferred initialized command after final validation fails.</summary>
    protected virtual Exception RejectInitializedCommand(
        DbCommand command,
        DbCommandMethod method,
        Exception primary
    ) => ExecutionObservation is { RequiresTypedCallbacks: true } observer
        ? observer.RejectTypedCreation(command, primary)
        : RejectOwnedCommand(command, primary);

    /// <summary>Preserves the original failure while releasing a newly rejected command.</summary>
    protected virtual Exception RejectOwnedCommand(
        DbCommand owner,
        Exception primary
    ) => GraphReadCleanup.Capture(owner, primary)!;

    /// <summary>Preserves the original failure while releasing a newly rejected suppressed reader.</summary>
    protected virtual Exception RejectOwnedReader(
        DbDataReader owner,
        Exception primary
    ) => GraphReadCleanup.Capture(owner, primary)!;

    /// <summary>Drains mandatory rejection cleanup without canceling an already transferred reader.</summary>
    protected virtual async ValueTask<Exception> RejectOwnedReaderAsync(
        DbDataReader owner,
        Exception primary
    ) => (await GraphReadCleanup
        .CaptureAsync(owner, primary)
        .ConfigureAwait(false))!;

    /// <inheritdoc />
    public override InterceptionResult<DbCommand> CommandCreating(
        IRelationalConnection connection,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeCreation(this, connection, null, commandId)
            ?? default;

        BindCreation(commandId, null);

        var result = Inner.CommandCreating(
            connection,
            commandMethod,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

        observation.CompleteCreation();

        return result;
    }

    /// <inheritdoc />
    public override DbCommand CommandCreated(
        IRelationalConnection connection,
        DbCommand command,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        var observer = ExecutionObservation;
        using var observation = observer?.BeforeCreation(this, connection, command, commandId)
            ?? default;

        var result = Inner.CommandCreated(
            connection,
            command,
            commandMethod,
            context,
            commandId,
            connectionId,
            startTime,
            duration,
            commandSource);

        try
        {
            observer?.ValidateTypedCreated(result, commandMethod, commandSource);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                observer is { RequiresTypedCallbacks: true }
                    ? observer.RejectTypedCreation(result, primary)
                    : primary);

            throw;
        }

        BindCreation(commandId, result);
        observation.CompleteCreation();

        return result;
    }

    /// <inheritdoc />
    public override DbCommand CommandInitialized(
        IRelationalConnection connection,
        DbCommand command,
        DbCommandMethod commandMethod,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        var observer = ExecutionObservation;
        using var observation = observer?.BeforeCreation(this, connection, command, commandId)
            ?? default;

        var result = command;

        try
        {
            observer?.CaptureTypedInitialized(command, commandMethod, commandSource);
            result = Inner.CommandInitialized(
                connection,
                command,
                commandMethod,
                context,
                commandId,
                connectionId,
                startTime,
                duration,
                commandSource);

            if (observer is { RequiresTypedCallbacks: true })
            {
                observer.ValidateProtectionCommand(result);
            }
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                observer is { RequiresTypedCallbacks: true }
                    ? observer.RejectTypedCreation(result, primary)
                    : primary);

            throw;
        }

        BindCreation(commandId, result);

        try
        {
            ValidateDispatch(result, commandId);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(RejectInitializedCommand(result, commandMethod, primary));

            throw;
        }

        observation.CompleteCreation();

        return result;
    }

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> CommandReaderExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        BindBeforeDispatch(command, commandId);
        var result = Inner.CommandReaderExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

        try
        {
            ValidateDispatch(command, commandId);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                result.HasResult
                    ? RejectOwnedReader(result.Result, primary)
                    : primary);

            throw;
        }

        observation.CompleteExecuting(result.HasResult);

        if (!result.HasResult
            && NodeIndexReadPreparationLease is { } lease)
        {
            MySqlGraphNodeIndexReadPreparation.Prepare(lease, command);
        }

        return result;
    }

    /// <inheritdoc />
    public override InterceptionResult<object> CommandScalarExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        BindBeforeDispatch(command, commandId);
        var result = Inner.CommandScalarExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

        ValidateDispatch(command, commandId);
        observation.CompleteExecuting(result.HasResult);

        return result;
    }

    /// <inheritdoc />
    public override InterceptionResult<int> CommandNonQueryExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        BindBeforeDispatch(command, commandId);
        var result = Inner.CommandNonQueryExecuting(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            startTime,
            commandSource);

        ValidateDispatch(command, commandId);
        observation.CompleteExecuting(result.HasResult);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>> CommandReaderExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        try
        {
            BindBeforeDispatch(command, commandId);
            var pending = Inner.CommandReaderExecutingAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource,
                cancellationToken);

            var validated = pending.IsCompletedSuccessfully
                ? CheckReaderResult(pending.Result, command, commandId, observation)
                : AfterReaderExecutingAsync(pending, command, commandId, observation);

            return NodeIndexReadPreparationLease is { } lease
                ? MySqlGraphNodeIndexReadPreparation.AfterCallbacksAsync(lease, command, validated, cancellationToken)
                : validated;
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<object>> CommandScalarExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        try
        {
            BindBeforeDispatch(command, commandId);
            var pending = Inner.CommandScalarExecutingAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource,
                cancellationToken);

            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                ValidateDispatch(command, commandId);
                observation.CompleteExecuting(result.HasResult);
                observation.Dispose();

                return ValueTask.FromResult(result);
            }

            return AfterExecutingAsync(pending, command, commandId, observation);
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> CommandNonQueryExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observation = ExecutionObservation?.BeforeExecuting(this, command, commandId) ?? default;

        try
        {
            BindBeforeDispatch(command, commandId);
            var pending = Inner.CommandNonQueryExecutingAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource,
                cancellationToken);

            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                ValidateDispatch(command, commandId);
                observation.CompleteExecuting(result.HasResult);
                observation.Dispose();

                return ValueTask.FromResult(result);
            }

            return AfterExecutingAsync(pending, command, commandId, observation);
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override DbDataReader CommandReaderExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DbDataReader methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        var observer = ExecutionObservation;
        using var observation = observer?.BeforeReaderExecuted(this, command, commandId, methodResult)
            ?? default;

        var result = methodResult;

        try
        {
            result = Inner.CommandReaderExecuted(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource);

            observation.CompleteExecuted();

            return observer?.TypedReaderResult(command, result) ?? result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                observer is { RequiresTypedCallbacks: true }
                    ? observer.RejectTypedReader(result, primary)
                    : primary);

            throw;
        }
    }

    /// <inheritdoc />
    public override object? CommandScalarExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        object? methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeExecuted(this, command, commandId) ?? default;

        var result = Inner.CommandScalarExecuted(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource);

        observation.CompleteExecuted();

        return result;
    }

    /// <inheritdoc />
    public override int CommandNonQueryExecuted(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        int methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        using var observation = ExecutionObservation?.BeforeNonQueryExecuted(this, command, commandId, methodResult)
            ?? default;

        var result = Inner.CommandNonQueryExecuted(
            connection,
            command,
            logCommandText,
            context,
            commandId,
            connectionId,
            methodResult,
            startTime,
            duration,
            commandSource);

        observation.CompleteExecuted();

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<DbDataReader> CommandReaderExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DbDataReader methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observer = ExecutionObservation;

        if (observer is null)
        {
            return Inner.CommandReaderExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);
        }

        var observation = observer.BeforeReaderExecuted(this, command, commandId, methodResult);

        try
        {
            var pending = Inner.CommandReaderExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);

            if (observer.RequiresTypedCallbacks)
            {
                return AfterTypedReaderExecutedAsync(pending, observation, observer, command, methodResult);
            }

            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                observation.CompleteExecuted();
                observation.Dispose();

                return ValueTask.FromResult(result);
            }

            return AfterExecutedAsync(pending, observation);
        }
        catch (Exception primary)
        {
            if (observer.RequiresTypedCallbacks)
            {
                return RejectTypedReaderExecutedAsync(observer, observation, methodResult, primary);
            }

            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override ValueTask<object?> CommandScalarExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        object? methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observer = ExecutionObservation;

        if (observer is null)
        {
            return Inner.CommandScalarExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);
        }

        var observation = observer.BeforeExecuted(this, command, commandId);

        try
        {
            var pending = Inner.CommandScalarExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);

            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                observation.CompleteExecuted();
                observation.Dispose();

                return ValueTask.FromResult(result);
            }

            return AfterExecutedAsync(pending, observation);
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override ValueTask<int> CommandNonQueryExecutedAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        int methodResult,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        var observer = ExecutionObservation;

        if (observer is null)
        {
            return Inner.CommandNonQueryExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);
        }

        var observation = observer.BeforeNonQueryExecuted(this, command, commandId, methodResult);

        try
        {
            var pending = Inner.CommandNonQueryExecutedAsync(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                methodResult,
                startTime,
                duration,
                commandSource,
                cancellationToken);

            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                observation.CompleteExecuted();
                observation.Dispose();

                return ValueTask.FromResult(result);
            }

            return AfterExecutedAsync(pending, observation);
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override void CommandError(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        Exception exception,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        BeforeFault(command, commandId, exception);
        using var callback = ExecutionObservation?.BeforeError(this, command, commandId) ?? default;
        Inner.CommandError(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            exception,
            startTime,
            duration,
            commandSource);

        callback.CompleteError();
    }

    /// <inheritdoc />
    public override Task CommandErrorAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        Exception exception,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        BeforeFault(command, commandId, exception);
        var callback = ExecutionObservation?.BeforeError(this, command, commandId) ?? default;

        try
        {
            var pending = Inner.CommandErrorAsync(
                connection,
                command,
                logCommandText,
                context,
                executeMethod,
                commandId,
                connectionId,
                exception,
                startTime,
                duration,
                commandSource,
                cancellationToken);

            callback.HoldErrorTask(pending);

            return pending;
        }
        catch
        {
            callback.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override void CommandCanceled(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource
    )
    {
        BeforeFault(command, commandId, null);
        using var callback = ExecutionObservation?.BeforeError(this, command, commandId) ?? default;
        Inner.CommandCanceled(
            connection,
            command,
            logCommandText,
            context,
            executeMethod,
            commandId,
            connectionId,
            startTime,
            duration,
            commandSource);

        callback.CompleteError();
    }

    /// <inheritdoc />
    public override Task CommandCanceledAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        DbCommandMethod executeMethod,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        TimeSpan duration,
        CommandSource commandSource,
        CancellationToken cancellationToken
    )
    {
        BeforeFault(command, commandId, null);
        var callback = ExecutionObservation?.BeforeError(this, command, commandId) ?? default;

        try
        {
            var pending = Inner.CommandCanceledAsync(
                connection,
                command,
                logCommandText,
                context,
                executeMethod,
                commandId,
                connectionId,
                startTime,
                duration,
                commandSource,
                cancellationToken);

            callback.HoldErrorTask(pending);

            return pending;
        }
        catch
        {
            callback.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public override InterceptionResult DataReaderDisposing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime,
        TimeSpan duration
    )
    {
        var observer = ExecutionObservation;

        if (observer?.OwnsTypedReader(command) is not true)
        {
            return Inner.DataReaderDisposing(
                connection,
                command,
                dataReader,
                commandId,
                recordsAffected,
                readCount,
                startTime,
                duration);
        }

        try
        {
            var owner = dataReader is MySqlGraphNativeReaderView view
                ? view.CleanupOwner
                : dataReader;

            var result = Inner.DataReaderDisposing(
                connection,
                command,
                owner,
                commandId,
                recordsAffected,
                readCount,
                startTime,
                duration);

            observer.ObserveTypedDisposal(command, result.IsSuppressed);

            return result;
        }
        catch (Exception failure)
        {
            observer.RecordTypedCleanup(failure);

            if (!observer.TypedCleanupStarted)
            {
                observer.ThrowRecordedTypedFailure();
            }

            return default;
        }
    }

    /// <inheritdoc />
    public override InterceptionResult DataReaderClosing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    )
    {
        var observer = ExecutionObservation;

        if (observer?.OwnsTypedReader(command) is not true)
        {
            return Inner.DataReaderClosing(
                connection,
                command,
                dataReader,
                commandId,
                recordsAffected,
                readCount,
                startTime);
        }

        try
        {
            var owner = dataReader is MySqlGraphNativeReaderView view
                ? view.CleanupOwner
                : dataReader;

            return Inner.DataReaderClosing(
                connection,
                command,
                owner,
                commandId,
                recordsAffected,
                readCount,
                startTime);
        }
        catch (Exception failure)
        {
            observer.RecordTypedCleanup(failure);

            if (!observer.TypedCleanupStarted)
            {
                observer.ThrowRecordedTypedFailure();
            }

            return default;
        }
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> DataReaderClosingAsync(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    )
    {
        var observer = ExecutionObservation;

        if (observer?.OwnsTypedReader(command) is not true)
        {
            return Inner.DataReaderClosingAsync(
                connection,
                command,
                dataReader,
                commandId,
                recordsAffected,
                readCount,
                startTime);
        }

        return CloseTypedReaderAsync(
            connection,
            command,
            dataReader,
            commandId,
            recordsAffected,
            readCount,
            startTime,
            observer);
    }

    private async ValueTask<InterceptionResult> CloseTypedReaderAsync(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader reader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime,
        MySqlGraphCommandExecutionObservation observer
    )
    {
        try
        {
            var owner = reader is MySqlGraphNativeReaderView view
                ? view.CleanupOwner
                : reader;

            return await Inner
                .DataReaderClosingAsync(
                    connection,
                    command,
                    owner,
                    commandId,
                    recordsAffected,
                    readCount,
                    startTime)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            observer.RecordTypedCleanup(failure);

            if (!observer.TypedCleanupStarted)
            {
                observer.ThrowRecordedTypedFailure();
            }

            return default;
        }
    }

    /// <inheritdoc />
    public override bool ShouldLogCommandCreate(
        DateTimeOffset now
    )
    {
        var result = Inner.ShouldLogCommandCreate(now);

        return ExecutionObservation is { RequiresNativeCallbacks: true } || result;
    }

    /// <inheritdoc />
    public override bool ShouldLogCommandExecute(
        DateTimeOffset now
    )
    {
        var result = Inner.ShouldLogCommandExecute(now);
        var observer = ExecutionObservation;
        result |= observer is { RequiresNativeCallbacks: true };
        result |= NodeIndexReadPreparationLease is not null;
        observer?.ShouldLog(this, result);

        return result;
    }

    /// <inheritdoc />
    public override bool ShouldLogDataReaderClose(
        DateTimeOffset now
    )
    {
        var result = Inner.ShouldLogDataReaderClose(now);

        return ExecutionObservation is { HasTypedReader: true } || result;
    }

    /// <inheritdoc />
    public override bool ShouldLogDataReaderDispose(
        DateTimeOffset now
    )
    {
        var result = Inner.ShouldLogDataReaderDispose(now);

        return ExecutionObservation is { HasTypedReader: true } || result;
    }

    /// <summary>
    /// Consumes selected pending callback work once while retaining its outer stage through unwinding.
    /// </summary>
    private async ValueTask<InterceptionResult<T>> AfterExecutingAsync<T>(
        ValueTask<InterceptionResult<T>> pending,
        DbCommand command,
        Guid commandId,
        MySqlGraphCommandExecutionObservation.Callback observation
    )
    {
        // WHY: An issued callback can return a suppressed reader. Its receipt and observation must complete together
        // before the result leaves this owner.

        using (observation)
        {
            var result = await pending.ConfigureAwait(false);
            ValidateDispatch(command, commandId);
            observation.CompleteExecuting(result.HasResult);

            return result;
        }
    }

    /// <summary>Adopts the actual suppressed reader only after final dispatch validation succeeds.</summary>
    private ValueTask<InterceptionResult<DbDataReader>> CheckReaderResult(
        InterceptionResult<DbDataReader> result,
        DbCommand command,
        Guid commandId,
        MySqlGraphCommandExecutionObservation.Callback observation
    )
    {
        try
        {
            ValidateDispatch(command, commandId);
            observation.CompleteExecuting(result.HasResult);
            observation.Dispose();

            return ValueTask.FromResult(result);
        }
        catch (Exception primary)
        {
            observation.Dispose();

            return RejectReaderAsync(result, primary);
        }
    }

    /// <summary>Drains an issued callback before adopting or rejecting its transferred reader.</summary>
    private async ValueTask<InterceptionResult<DbDataReader>> AfterReaderExecutingAsync(
        ValueTask<InterceptionResult<DbDataReader>> pending,
        DbCommand command,
        Guid commandId,
        MySqlGraphCommandExecutionObservation.Callback observation
    )
    {
        try
        {
            var result = await pending.ConfigureAwait(false);

            return await CheckReaderResult(result, command, commandId, observation)
                .ConfigureAwait(false);
        }
        catch
        {
            observation.Dispose();

            throw;
        }
    }

    private async ValueTask<InterceptionResult<DbDataReader>> RejectReaderAsync(
        InterceptionResult<DbDataReader> result,
        Exception primary
    )
    {
        // WHY: The issued callback owns its token; mandatory cleanup cannot detach a returned reader.
        var failure = result.HasResult
            ? await RejectOwnedReaderAsync(result.Result, primary)
                .ConfigureAwait(false)
            : primary;

        GraphReadCleanup.Throw(failure);

        return default;
    }

    /// <summary>Preserves native-completed provenance until the actual asynchronous Host callback ends.</summary>
    private static async ValueTask<DbDataReader> AfterTypedReaderExecutedAsync(
        ValueTask<DbDataReader> pending,
        MySqlGraphCommandExecutionObservation.Callback observation,
        MySqlGraphCommandExecutionObservation observer,
        DbCommand command,
        DbDataReader original
    )
    {
        // WHY: The issued reader callback must finish before its known reader is published or rejected; abandoning
        // the wait could leak that later result.

        using (observation)
        {
            var result = original;

            try
            {
                result = await pending.ConfigureAwait(false);
                observation.CompleteExecuted();

                return observer.TypedReaderResult(command, result);
            }
            catch (Exception primary)
            {
                if (observer.RequiresTypedCallbacks)
                {
                    GraphReadCleanup.Throw(
                        await observer
                            .RejectTypedReaderAsync(result, primary)
                            .ConfigureAwait(false));
                }

                throw;
            }
        }
    }

    private static async ValueTask<DbDataReader> RejectTypedReaderExecutedAsync(
        MySqlGraphCommandExecutionObservation observer,
        MySqlGraphCommandExecutionObservation.Callback observation,
        DbDataReader original,
        Exception primary
    )
    {
        using (observation)
        {
            var failure = await observer
                .RejectTypedReaderAsync(original, primary)
                .ConfigureAwait(false);

            return await ValueTask
                .FromException<DbDataReader>(failure)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Preserves native-completed provenance until the actual asynchronous Host callback ends.</summary>
    private static async ValueTask<T> AfterExecutedAsync<T>(
        ValueTask<T> pending,
        MySqlGraphCommandExecutionObservation.Callback observation
    )
    {
        // WHY: This completes an issued callback result and its observation; the producer already received
        // cancellation and receipt publication must finish.

        using (observation)
        {
            var result = await pending.ConfigureAwait(false);
            observation.CompleteExecuted();

            return result;
        }
    }
}
