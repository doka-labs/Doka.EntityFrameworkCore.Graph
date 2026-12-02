namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalCommandDiagnosticsForwarder
{
    /// <inheritdoc />
    public virtual void CommandError(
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
    ) => Inner.CommandError(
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

    /// <inheritdoc />
    public virtual Task CommandErrorAsync(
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
    ) => Inner.CommandErrorAsync(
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

    /// <inheritdoc />
    public virtual void CommandCanceled(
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
    ) => Inner.CommandCanceled(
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

    /// <inheritdoc />
    public virtual Task CommandCanceledAsync(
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
    ) => Inner.CommandCanceledAsync(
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

    /// <inheritdoc />
    public virtual InterceptionResult DataReaderDisposing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime,
        TimeSpan duration
    ) => Inner.DataReaderDisposing(
        connection,
        command,
        dataReader,
        commandId,
        recordsAffected,
        readCount,
        startTime,
        duration);

    /// <inheritdoc />
    public virtual InterceptionResult DataReaderClosing(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    ) => Inner.DataReaderClosing(
        connection,
        command,
        dataReader,
        commandId,
        recordsAffected,
        readCount,
        startTime);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult> DataReaderClosingAsync(
        IRelationalConnection connection,
        DbCommand command,
        DbDataReader dataReader,
        Guid commandId,
        int recordsAffected,
        int readCount,
        DateTimeOffset startTime
    ) => Inner.DataReaderClosingAsync(
        connection,
        command,
        dataReader,
        commandId,
        recordsAffected,
        readCount,
        startTime);

    /// <inheritdoc />
    public virtual bool ShouldLogDataReaderClose(
        DateTimeOffset now
    ) => Inner.ShouldLogDataReaderClose(now);

    /// <inheritdoc />
    public virtual bool ShouldLogDataReaderDispose(
        DateTimeOffset now
    ) => Inner.ShouldLogDataReaderDispose(now);
}
