namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>A Host command interceptor that changes the first Graph command containing a marker text.</summary>
internal sealed class HostCommandRewrite : DbCommandInterceptor
{
    private readonly string _marker;
    private readonly Action<DbCommand> _rewrite;
    private int _rewritten;

    public HostCommandRewrite(
        string marker,
        Action<DbCommand> rewrite
    )
    {
        _marker = marker;
        _rewrite = rewrite;
    }

    internal List<string> Commands { get; } = [];

    internal bool Armed { get; set; } = true;

    internal int Rewritten => _rewritten;

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Rewrite(command);

        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Rewrite(command);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Rewrite(command);

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default
    )
    {
        Rewrite(command);

        return ValueTask.FromResult(result);
    }

    private void Rewrite(
        DbCommand command
    )
    {
        lock (Commands)
        {
            Commands.Add(command.CommandText);
        }

        if (Armed
            && _rewritten == 0
            && command.CommandText.Contains(_marker, StringComparison.Ordinal))
        {
            _rewrite(command);
            Interlocked.Increment(ref _rewritten);
        }
    }
}
