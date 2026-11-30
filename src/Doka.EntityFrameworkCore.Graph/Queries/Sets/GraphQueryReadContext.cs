namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns the native read participants for one terminal, including all composed graph sources.</summary>
internal sealed class GraphQueryReadContext : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _disposalOrder = [];

    private readonly Dictionary<object, IAsyncDisposable> _owners = new(
        ReferenceEqualityComparer.Instance
    );

    private bool _disposed;

    internal GraphQueryReadContext(
        GraphQueryOptions options,
        CancellationToken cancellationToken,
        SetQueryOperation operation = SetQueryOperation.List
    )
    {
        Execution = new GraphExecutionScope(options, cancellationToken);
        Operation = operation;
    }

    internal GraphExecutionScope Execution { get; }
    internal SetQueryOperation Operation { get; }
    internal bool SupportsLongPageOffsets { get; set; }
    internal GraphQueryPageBasisPlatform? PageBasisPlatform { get; set; }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _disposalOrder.Count - 1; index >= 0; index--)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(_disposalOrder[index], failure)
                .ConfigureAwait(false);
        }

        _owners.Clear();
        _disposalOrder.Clear();
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Checks every opened native participant before consuming or publishing another result row.</summary>
    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Execution.Checkpoint(cancellationToken);

        // WHY: Validate indexed participants sequentially under the shared execution and cancellation context.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _disposalOrder.Count; index++)
        {
            if (_disposalOrder[index] is IGraphQueryReadParticipant participant)
            {
                participant.Validate(Execution, cancellationToken);
            }
        }
    }

    internal T GetOrCreate<T>(
        object key,
        Func<T> factory
    )
        where T : class, IAsyncDisposable
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_owners.TryGetValue(key, out var owner))
        {
            return (T)owner;
        }

        var created = factory();
        _owners.Add(key, created);
        _disposalOrder.Add(created);

        return created;
    }
}

/// <summary>Validates actual borrowed native ownership without reacquiring or querying a participant.</summary>
internal interface IGraphQueryReadParticipant
{
    void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
