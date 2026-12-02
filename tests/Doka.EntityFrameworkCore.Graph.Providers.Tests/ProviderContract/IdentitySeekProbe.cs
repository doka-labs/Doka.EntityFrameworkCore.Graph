namespace Doka.Graph.Providers.Tests;

/// <summary>Observes real native continuation commands without instrumenting product code.</summary>
internal sealed class IdentitySeekProbe : DbCommandInterceptor
{
    private int _seekCommands;
    internal int SeekCommands => Volatile.Read(ref _seekCommands);
    internal void Reset() => Interlocked.Exchange(ref _seekCommands, 0);

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Observe(command);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>>
        ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
    {
        Observe(command);

        return ValueTask.FromResult(result);
    }

    private void Observe(
        DbCommand command
    )
    {
        if (command.CommandText.Contains("dg_seek_", StringComparison.Ordinal)
            && command.CommandText.Contains("SeekEdges", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _seekCommands);
        }
    }
}
