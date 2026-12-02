namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeReaderView
{
    public override void Close()
    {
        if (!BeginClose())
        {
            return;
        }

        try
        {
            CleanupOwner.Close();
            _closeState = CleanupState.Completed;
        }
        catch (Exception failure)
        {
            FailedClose(failure);
        }
    }

    public override Task CloseAsync() => BeginClose()
        ? CloseCoreAsync()
        : Task.CompletedTask;

    private bool BeginClose()
    {
        // WHY: DbDataReader base disposal invokes virtual Close after this owner already disposed both readers.
        if (_disposeState is not CleanupState.NotStarted)
        {
            return false;
        }

        if (_closeState is CleanupState.Pending)
        {
            throw new InvalidOperationException("Await the serialized native reader close.");
        }

        if (_closeState is CleanupState.Completed)
        {
            return false;
        }

        _closeState = CleanupState.Pending;

        return true;
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            await CleanupOwner
                .CloseAsync()
                .ConfigureAwait(false);

            _closeState = CleanupState.Completed;
        }
        catch (Exception failure)
        {
            FailedClose(failure);
        }
    }

    private void FailedClose(
        Exception failure
    )
    {
        _closeState = CleanupState.Completed;
        Capture(failure);

        if (!_observer.TypedCleanupStarted)
        {
            _observer.ThrowRecordedTypedFailure();
        }
    }

    protected override void Dispose(
        bool disposing
    )
    {
        var dispose = disposing && BeginDispose();

        try
        {
            if (!dispose)
            {
                return;
            }

            Capture(GraphReadCleanup.Capture(CleanupOwner, null));

            if (!_native.IsClosed)
            {
                Capture(GraphReadCleanup.Capture(_native, null));
            }

            EndDispose();
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        var dispose = BeginDispose();

        try
        {
            if (!dispose)
            {
                return;
            }

            _disposeTask = DisposeCoreAsync();
            await _disposeTask.ConfigureAwait(false);
        }
        finally
        {
            // WHY: Completed ownership makes the framework's synchronous virtual Dispose/Close path a no-op.
            await base
                .DisposeAsync()
                .ConfigureAwait(false);
        }
    }

    private bool BeginDispose()
    {
        if (_disposeState is CleanupState.Pending)
        {
            throw new InvalidOperationException("Await the serialized native reader disposal.");
        }

        if (_disposeState is CleanupState.Completed)
        {
            return false;
        }

        _disposeState = CleanupState.Pending;

        return true;
    }

    private async Task DisposeCoreAsync()
    {
        Capture(
            await GraphReadCleanup
                .CaptureAsync(CleanupOwner, null)
                .ConfigureAwait(false));

        if (!_native.IsClosed)
        {
            Capture(
                await GraphReadCleanup
                    .CaptureAsync(_native, null)
                    .ConfigureAwait(false));
        }

        EndDispose();
    }

    private void Capture(
        Exception? failure
    )
    {
        if (failure is null)
        {
            return;
        }

        // WHY: EF skips its command and connection-reference cleanup when reader disposal throws.
        // The same producer publishes these ordered failures before any shaped rows can escape.
        _observer.RecordTypedCleanup(failure);
    }

    private void EndDispose()
    {
        _disposeState = CleanupState.Completed;

        if (!_observer.TypedCleanupStarted)
        {
            _observer.ThrowRecordedTypedFailure();
        }
    }
}
