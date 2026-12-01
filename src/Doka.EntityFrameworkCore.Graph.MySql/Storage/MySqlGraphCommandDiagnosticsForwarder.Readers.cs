namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphCommandDiagnosticsForwarder
{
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
}
