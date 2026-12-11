namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Releasing it runs database I/O (closing the shared native read session), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Shares one actual native read owner across every graph/result participant of one terminal.</summary>
internal sealed class GraphRelationalSetReadOwner
    : IAsyncDisposable, IGraphQueryReadParticipant
{
    private readonly GraphRelationalReadPlatform _platform;
    private readonly List<IReadOnlySet<Expression>> _roots;

    private GraphRelationalReadSession? _session;

    public GraphRelationalSetReadOwner(
        GraphRelationalReadPlatform platform
    )
    {
        _platform = platform;
        _roots = [];
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _session?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <inheritdoc />
    public void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _session?.Validate(execution, cancellationToken);

    internal void RegisterRoots(
        IReadOnlySet<Expression> roots
    ) => _roots.Add(roots);

    internal bool OwnsRoot(
        Expression root
    ) => _roots.Any(roots => roots.Contains(root));

    internal async ValueTask<GraphRelationalReadSession> SessionAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        binding.ValidateReferenceAddress();

        if (_session is null)
        {
            _session = await _platform
                .OpenSessionAsync(binding, execution, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (!ReferenceEquals(_session.Context, binding.Context))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A composed result participant must use the same actual Host context.");
        }

        _session.Validate(execution, cancellationToken);

        return _session;
    }
}
