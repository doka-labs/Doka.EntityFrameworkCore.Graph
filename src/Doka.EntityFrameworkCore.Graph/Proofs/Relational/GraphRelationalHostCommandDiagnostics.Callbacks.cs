namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostCommandDiagnostics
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = Inner.CommandReaderExecuting(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource);

            if (observed is not null)
            {
                observed.ReadyReader(result);
            }

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = Inner.CommandScalarExecuting(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource);

            observed?.Ready(result.HasResult);

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = Inner.CommandNonQueryExecuting(
                connection,
                command,
                logCommandText,
                context,
                commandId,
                connectionId,
                startTime,
                commandSource);

            observed?.Ready(result.HasResult);

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<DbDataReader>> CommandReaderExecutingAsync(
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = await Inner
                .CommandReaderExecutingAsync(
                    connection,
                    command,
                    logCommandText,
                    context,
                    commandId,
                    connectionId,
                    startTime,
                    commandSource,
                    cancellationToken)
                .ConfigureAwait(false);

            if (observed is not null)
            {
                await observed
                    .ReadyReaderAsync(result)
                    .ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<object>> CommandScalarExecutingAsync(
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = await Inner
                .CommandScalarExecutingAsync(
                    connection,
                    command,
                    logCommandText,
                    context,
                    commandId,
                    connectionId,
                    startTime,
                    commandSource,
                    cancellationToken)
                .ConfigureAwait(false);

            observed?.Ready(result.HasResult);

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
    }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<int>> CommandNonQueryExecutingAsync(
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
        var observed = Before(connection, command, commandId, commandSource);

        try
        {
            var result = await Inner
                .CommandNonQueryExecutingAsync(
                    connection,
                    command,
                    logCommandText,
                    context,
                    commandId,
                    connectionId,
                    startTime,
                    commandSource,
                    cancellationToken)
                .ConfigureAwait(false);

            observed?.Ready(result.HasResult);

            return result;
        }
        catch (Exception primary)
        {
            observed?.Failed(primary);

            throw;
        }
    }
}
