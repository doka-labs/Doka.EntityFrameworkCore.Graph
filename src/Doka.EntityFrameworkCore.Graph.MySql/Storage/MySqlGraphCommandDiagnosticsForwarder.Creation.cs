namespace Doka.EntityFrameworkCore.Graph.MySql;

internal abstract partial class MySqlGraphCommandDiagnosticsForwarder
{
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
    public override bool ShouldLogCommandCreate(
        DateTimeOffset now
    )
    {
        var result = Inner.ShouldLogCommandCreate(now);

        return ExecutionObservation is { RequiresNativeCallbacks: true } || result;
    }
}
