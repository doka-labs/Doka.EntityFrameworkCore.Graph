namespace Doka.EntityFrameworkCore.Graph.MySql;

internal abstract partial class MySqlGraphCommandDiagnosticsForwarder
{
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
}
