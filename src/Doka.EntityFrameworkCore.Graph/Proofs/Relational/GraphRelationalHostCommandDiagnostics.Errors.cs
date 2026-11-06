namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostCommandDiagnostics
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
        // WHY: The native failure precedes Host error callbacks. A callback failure is cleanup,
        // never a replacement for the original database exception or its cancellation token.
        _loan?.Failed(exception);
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
        _loan?.Failed(exception);

        return Inner.CommandErrorAsync(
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
    }
}
