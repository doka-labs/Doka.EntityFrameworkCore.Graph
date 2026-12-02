namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one deferred semantic description and a committed parent alias.</summary>
internal abstract class GraphJourneyWork<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    protected readonly GraphExecutionScope Execution;
    protected readonly GraphJourneyStateStore<TNodeKey, TEdgeKey> State;
    private readonly GraphRetainedRole _role;
    private bool _disposed;

    protected GraphJourneyWork(
        GraphExecutionScope execution,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int parent,
        GraphJourneyPriority priority,
        GraphRetainedRole role = GraphRetainedRole.TemporalContinuation
    )
    {
        execution.Retain(1, role);

        try
        {
            state.AddReference(parent);
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, 1, primary, role));

            throw;
        }

        _role = role;
        Execution = execution;
        State = state;
        Parent = parent;
        Priority = priority;
    }

    internal int Parent { get; }

    /// <summary>Gets or updates the queued mathematical key; explicit collection observes its width.</summary>
    internal GraphJourneyPriority Priority
    {
        get;
        set
        {
            field = value;
            Execution.Observations?.ObserveMagnitude(GraphObservationNumeric.PriorityPrimary, value.Primary);
        }
    }

    /// <summary>Identifies negative-only proof work; ordinary work wins equal full pairs.</summary>
    internal virtual bool IsBoundaryWork => false;

    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Execution.Observations?.RecordWork(GraphObservationMetric.WorkCleanups);
        Exception? failure;
        try
        {
            failure = await CloseAsync(null)
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = State.CaptureRelease(Parent, failure);
        failure = GraphReadCleanup.Release(Execution, 1, failure, _role);
        CleanupFailed |= failure is not null;
        GraphReadCleanup.Throw(failure);
    }

    protected virtual ValueTask<Exception?> CloseAsync(
        Exception? primary
    ) => ValueTask.FromResult(primary);

    protected void NoteCleanupFailure(
        bool failed
    ) => CleanupFailed |= failed;
}
