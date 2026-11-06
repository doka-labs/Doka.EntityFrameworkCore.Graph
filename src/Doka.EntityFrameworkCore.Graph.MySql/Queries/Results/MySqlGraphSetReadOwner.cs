namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Shares one native session across every graph source participating in a composed terminal.</summary>
internal sealed class MySqlGraphSetReadOwner : IAsyncDisposable, IGraphQueryReadParticipant
{
    private readonly List<IReadOnlySet<Expression>> _resultRoots = [];
    private MySqlGraphSession? _session;

    public ValueTask DisposeAsync() => _session?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <inheritdoc />
    public void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        _session?.Validate(cancellationToken);
    }

    internal void RegisterRoots(
        IReadOnlySet<Expression> roots
    ) => _resultRoots.Add(roots);

    internal bool OwnsRoot(
        Expression root
    ) => _resultRoots.Any(roots => roots.Contains(root));

    internal async ValueTask<MySqlGraphSession> SessionAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        _session ??= await MySqlGraphSession
            .OpenAsync(binding, execution, true, cancellationToken)
            .ConfigureAwait(false);

        return _session.ForBinding(binding);
    }
}
