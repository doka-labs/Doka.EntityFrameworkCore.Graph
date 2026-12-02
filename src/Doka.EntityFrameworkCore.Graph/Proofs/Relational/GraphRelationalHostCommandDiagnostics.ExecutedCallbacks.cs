namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostCommandDiagnostics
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
        var observing = _loan;
        observing?.Executed(command, commandId, methodResult);

        var result = Inner.CommandReaderExecuted(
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

        if (observing is not null
            && !ReferenceEquals(result, methodResult))
        {
            var primary = Invalid("A Host callback replaced the selected save's genuine native reader.");
            observing.Failed(primary);

            try
            {
                // WHY: Host callbacks can violate annotations; a null replacement still preserves the primary failure.
                // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
                result?.Dispose();
            }
            catch (Exception cleanup)
            {
                observing.Store.Boundary.RecordCleanup(cleanup);
            }

            throw primary;
        }

        return result;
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
        var observing = _loan;
        observing?.Executed(command, commandId, null);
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

        RequireOriginalResult(observing, methodResult, result);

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
        var observing = _loan;
        observing?.Executed(command, commandId, null);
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

        RequireOriginalResult(observing, methodResult, result);

        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<DbDataReader> CommandReaderExecutedAsync(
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
        var observing = _loan;

        if (observing is not null)
        {
            await observing
                .ExecutedAsync(command, commandId, methodResult)
                .ConfigureAwait(false);
        }

        var result = await Inner
            .CommandReaderExecutedAsync(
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
                cancellationToken)
            .ConfigureAwait(false);

        if (observing is not null
            && !ReferenceEquals(result, methodResult))
        {
            var primary = Invalid("A Host callback replaced the selected save's genuine native reader.");
            observing.Failed(primary);

            try
            {
                // WHY: Host callbacks can violate annotations; a null replacement still preserves the primary failure.
                // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
                if (result is not null)
                {
                    await result
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
            }
            catch (Exception cleanup)
            {
                observing.Store.Boundary.RecordCleanup(cleanup);
            }

            throw primary;
        }

        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<object?> CommandScalarExecutedAsync(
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
        var observing = _loan;

        // WHY: Scalar completion has no reader; the async overload only disposes rejected readers.
        // ReSharper disable once MethodHasAsyncOverload
        observing?.Executed(command, commandId, null);
        var result = await Inner
            .CommandScalarExecutedAsync(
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
                cancellationToken)
            .ConfigureAwait(false);

        RequireOriginalResult(observing, methodResult, result);

        return result;
    }

    /// <inheritdoc />
    public override async ValueTask<int> CommandNonQueryExecutedAsync(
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
        var observing = _loan;

        // WHY: Nonquery completion has no reader; the async overload only disposes rejected readers.
        // ReSharper disable once MethodHasAsyncOverload
        observing?.Executed(command, commandId, null);
        var result = await Inner
            .CommandNonQueryExecutedAsync(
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
                cancellationToken)
            .ConfigureAwait(false);

        RequireOriginalResult(observing, methodResult, result);

        return result;
    }

    private static void RequireOriginalResult<T>(
        Loan? observing,
        T actual,
        T result
    )
    {
        if (observing is not null
            && !EqualityComparer<T>.Default.Equals(actual, result))
        {
            var primary = Invalid("A Host callback replaced the selected save's genuine native command result.");
            observing.Failed(primary);

            throw primary;
        }
    }
}
