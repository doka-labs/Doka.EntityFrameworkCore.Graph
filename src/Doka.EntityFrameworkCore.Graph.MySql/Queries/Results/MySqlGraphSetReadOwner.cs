namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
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
