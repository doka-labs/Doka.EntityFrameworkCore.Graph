namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphCommandDiagnosticsForwarder
{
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
}
