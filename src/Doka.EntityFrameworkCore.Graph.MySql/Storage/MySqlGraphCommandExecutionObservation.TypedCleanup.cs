namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphCommandExecutionObservation
{
    private Exception AppendTypedCleanup(
        Exception primary,
        Exception? cleanup
    ) => true switch
    {
        _ when cleanup is null => primary,
        _ when _envelope.Purpose is Purpose.TypedRead && _envelope.Dependency is { } relation =>
            MySqlGraphMutationCleanup.Append(relation.Frame.Boundary, primary, cleanup),
        _ => GraphReadCleanup.Combine(primary, cleanup),
    };

    /// <summary>Retains cleanup errors in attempt order until the same EF producer finishes all owners.</summary>
    internal void RecordTypedCleanup(
        Exception failure
    )
    {
        lock (_gate)
        {
            if (!_active
                || _envelope.Purpose is not Purpose.TypedRead)
            {
                return;
            }

            if (failure is GraphBudgetExceededException budget)
            {
                budget.MarkCleanupOrigin();
            }

            (_typedCleanup ??= []).Add(failure);
        }
    }

    private void BeginTypedCleanup(
        long version
    )
    {
        if (_active
            && _version == version
            && _envelope.Purpose is Purpose.TypedRead)
        {
            TypedCleanupStarted = true;
        }
    }

    private async ValueTask<Exception?> FinishTypedAsync(
        long version,
        Exception? primary,
        Exception? efCleanup
    )
    {
        if (!_active
            || _version != version
            || _envelope.Purpose is not Purpose.TypedRead
            || _envelope.Dependency is not { } relation)
        {
            return primary ?? TypedFailure("The native point projection lost its actual execution owner.");
        }

        var frame = relation.Frame;
        var incoming = primary;

        if (efCleanup is not null)
        {
            RecordTypedCaught(efCleanup);
        }

        if (_typedRejectedCreation is { } rejected
            && ReferenceEquals(primary, rejected))
        {
            _typedRejectedCreation = null;

            try
            {
                _lease.ValidateOwnership();
                await _lease
                    .Connection
                    .CloseAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                RecordTypedCleanup(cleanup);
            }
        }

        if (_typedReaderResult is MySqlGraphNativeReaderView view)
        {
            if (!view.CleanupAttempted
                && !ReferenceEquals(_typedSuppressedDisposal, _typedReaderCommand))
            {
                var cleanup = await GraphReadCleanup
                    .CaptureAsync(view, null)
                    .ConfigureAwait(false);

                if (cleanup is not null)
                {
                    RecordTypedCaught(cleanup);
                }
            }
            else if (view.CleanupPending)
            {
                var cleanup = await view
                    .AwaitCleanupAsync()
                    .ConfigureAwait(false);

                if (cleanup is not null
                    && !ReferenceEquals(cleanup, primary))
                {
                    RecordTypedCaught(cleanup);
                }
            }

            if (!view.CleanupAttempted
                && _nativeReader is { IsClosed: false } suppressedOriginal)
            {
                var cleanup = await GraphReadCleanup
                    .CaptureAsync(suppressedOriginal, null)
                    .ConfigureAwait(false);

                if (cleanup is not null)
                {
                    RecordTypedCaught(cleanup);
                }
            }
        }
        else if (_nativeReader is { IsClosed: false } original)
        {
            var cleanup = await GraphReadCleanup
                .CaptureAsync(original, null)
                .ConfigureAwait(false);

            if (cleanup is not null)
            {
                RecordTypedCaught(cleanup);
            }
        }

        return MergeTypedCleanup(frame, incoming);
    }

    /// <summary>Combines ordered cleanup failures and verifies final typed-reader completion synchronously.</summary>
    private Exception? MergeTypedCleanup(
        MySqlGraphMutationScope frame,
        Exception? incoming
    )
    {
        Exception? primary = null;

        if (_typedCleanup is { } failures)
        {
            _typedCleanup = null;

            // WHY: Merge the detached typed cleanup failures in order before falling back to the incoming exception.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var cleanupIndex = 0; cleanupIndex < failures.Count; cleanupIndex++)
            {
                var cleanup = failures[cleanupIndex];

                primary = MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
            }
        }

        primary ??= incoming;

        if (primary is null
            && (_ambiguous
                || _callbackActive
                || _typedReaderResult is null
                || _nativeReader is not { IsClosed: true }
                || !_readerExecuted
                || _stage is not Stage.Completed))
        {
            primary = TypedFailure("The native point projection did not finish its original reader and cleanup.");
        }

        return primary;
    }
}
