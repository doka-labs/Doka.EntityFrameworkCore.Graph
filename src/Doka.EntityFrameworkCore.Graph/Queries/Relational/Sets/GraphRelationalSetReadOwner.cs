namespace Doka.EntityFrameworkCore.Graph;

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
    ) =>
        _session?.Validate(execution, cancellationToken);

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
