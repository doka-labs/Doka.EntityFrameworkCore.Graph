namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Serializes phase admission, task publication and closure without holding a lock across IO.</summary>
internal sealed class GraphOnlinePhaseExecution
{
    private readonly object _gate = new();
    private Exception? _failure;
    private Task? _pending;
    private TaskCompletionSource<Task>? _publication;
    private bool _sealed;

    internal Exception? Failure
    {
        get
        {
            lock (_gate)
            {
                return _failure;
            }
        }
    }

    /// <summary>Reserves and publishes the drainable task before the native async prefix can execute.</summary>
    internal Task Begin(
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            if (_sealed)
            {
                throw new InvalidOperationException("The Host runner has already completed this phase boundary.");
            }

            if (_publication is not null)
            {
                var failure = new InvalidOperationException("An online rebuilding phase can be executed only once.");
                _failure ??= failure;

                throw failure;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                // WHY: A Host may swallow admission failure; sealing must still observe the original
                // cancellation without publishing a task whose native operation was never started.
                var failure = new OperationCanceledException(cancellationToken);
                _failure ??= failure;

                throw failure;
            }

            _publication = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);

            // WHY: Calling an async method runs its synchronous prefix before returning a Task.
            // Publishing this wrapper first closes that otherwise unobservable start/drain window.
            _pending = _publication.Task.Unwrap();

            return _pending;
        }
    }

    /// <summary>Connects the reserved task to the actual native task, preserving its cancellation identity.</summary>
    internal void Publish(
        Task work
    )
    {
        ArgumentNullException.ThrowIfNull(work);
        TaskCompletionSource<Task> publication;

        lock (_gate)
        {
            publication = _publication
                ?? throw new InvalidOperationException("Native phase work has no reserved publication owner.");
        }

        publication.SetResult(work);
    }

    /// <summary>Preserves a failed execution even if its Host callback catches the exception.</summary>
    internal void Fail(
        Exception failure
    )
    {
        lock (_gate)
        {
            _failure ??= failure;
        }
    }

    /// <summary>Atomically rejects future starts and captures every already reserved native task.</summary>
    internal GraphOnlinePhaseClosure Seal()
    {
        lock (_gate)
        {
            _sealed = true;

            return new GraphOnlinePhaseClosure(
                _pending ?? Task.CompletedTask,
                _pending is not null,
                _pending is { IsCompleted: false });
        }
    }
}

/// <summary>Preserves the runner-return observation while started work is drained asynchronously.</summary>
internal readonly record struct GraphOnlinePhaseClosure(
    Task Pending,
    bool Started,
    bool WasRunning
);
