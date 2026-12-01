namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalCommandDiagnosticsForwarder
{
    /// <inheritdoc />
    public virtual InterceptionResult<DbDataReader> CommandReaderExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) => Inner.CommandReaderExecuting(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource);

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    /// <inheritdoc />
    public virtual InterceptionResult<object> CommandScalarExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) => Inner.CommandScalarExecuting(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource);

    /// <inheritdoc />
    public virtual InterceptionResult<int> CommandNonQueryExecuting(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource
    ) => Inner.CommandNonQueryExecuting(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<DbDataReader>> CommandReaderExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) => Inner.CommandReaderExecutingAsync(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource,
        cancellationToken);

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<object>> CommandScalarExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) => Inner.CommandScalarExecutingAsync(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource,
        cancellationToken);

    /// <inheritdoc />
    public virtual ValueTask<InterceptionResult<int>> CommandNonQueryExecutingAsync(
        IRelationalConnection connection,
        DbCommand command,
        string logCommandText,
        DbContext? context,
        Guid commandId,
        Guid connectionId,
        DateTimeOffset startTime,
        CommandSource commandSource,
        CancellationToken cancellationToken
    ) => Inner.CommandNonQueryExecutingAsync(
        connection,
        command,
        logCommandText,
        context,
        commandId,
        connectionId,
        startTime,
        commandSource,
        cancellationToken);
}
