namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Records only EF reader commands to verify index IO independently of wall-clock speed.</summary>
internal sealed class IndexReadTrace : DbCommandInterceptor
{
    internal List<string> Reads { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Reads.Add(command.CommandText);

        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}
