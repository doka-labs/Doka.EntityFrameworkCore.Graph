namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalCommandDiagnosticsForwarder
{
    /// <inheritdoc />
    public virtual DbDataReader CommandReaderExecuted(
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
    ) => Inner.CommandReaderExecuted(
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

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    /// <inheritdoc />
    public virtual object? CommandScalarExecuted(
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
    ) => Inner.CommandScalarExecuted(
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

    /// <inheritdoc />
    public virtual int CommandNonQueryExecuted(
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
    ) => Inner.CommandNonQueryExecuted(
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

    /// <inheritdoc />
    public virtual ValueTask<DbDataReader> CommandReaderExecutedAsync(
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
    ) => Inner.CommandReaderExecutedAsync(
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

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    /// <inheritdoc />
    public virtual ValueTask<object?> CommandScalarExecutedAsync(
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
    ) => Inner.CommandScalarExecutedAsync(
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

    /// <inheritdoc />
    public virtual ValueTask<int> CommandNonQueryExecutedAsync(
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
    ) => Inner.CommandNonQueryExecutedAsync(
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
