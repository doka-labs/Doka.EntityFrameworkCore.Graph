namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphCommandDiagnosticsForwarder
{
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
