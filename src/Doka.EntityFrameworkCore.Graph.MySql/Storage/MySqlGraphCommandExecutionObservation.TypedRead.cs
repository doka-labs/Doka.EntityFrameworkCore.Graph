namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Observes typed-reader creation, iteration and uninterruptible cleanup in the original execution envelope.
/// </summary>
internal sealed partial class MySqlGraphCommandExecutionObservation
{
    /// <summary>Rejects foreign parameters before EF adds its genuine mapped inputs.</summary>
    internal void ValidateTypedCreated(
        DbCommand command,
        DbCommandMethod method,
        CommandSource source
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return;
            }

            _envelope.Dependency!.Value.RequireCurrent();

            if (command is not MySqlCommand
                || !ReferenceEquals(command.Connection, _lease.NativeConnection)
                || command.Parameters.Count != 0
                || method is not DbCommandMethod.ExecuteReader
                || source is not CommandSource.LinqQuery)
            {
                throw TypedFailure("The native point projection requires its genuine empty EF command.");
            }

            _typedCreatedCommand = command;
        }
    }

    /// <summary>Seals EF's actual once-converted inputs before the Host's initialized callback.</summary>
    internal void CaptureTypedInitialized(
        DbCommand command,
        DbCommandMethod method,
        CommandSource source
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return;
            }

            _envelope.Dependency!.Value.RequireCurrent();

            if (!ReferenceEquals(_typedCreatedCommand, command)
                || !MatchesNative(command)
                || command.CommandType is not CommandType.Text
                || method is not DbCommandMethod.ExecuteReader
                || source is not CommandSource.LinqQuery)
            {
                throw TypedFailure("The native point projection lost its generated EF command identity.");
            }

            if (HasOrdinaryEnvelope)
            {
                ValidateProtectionCommand(command);

                return;
            }

            var parameters = command.Parameters.Count == 0
                ? Array.Empty<MySqlGraphNativeParameter>()
                : new MySqlGraphNativeParameter[command.Parameters.Count];

            for (var index = 0; index < parameters.Length; index++)
            {
                if (command.Parameters[index] is not MySqlParameter { Direction: ParameterDirection.Input } parameter
                    || !MySqlGraphNativeParameter.Supports(parameter.Value))
                {
                    throw TypedFailure("The native point projection requires its genuine bound scalar inputs.");
                }

                parameters[index] = MySqlGraphNativeParameter.CaptureNative(parameter);

                if (parameter.Value is byte[])
                {
                    // WHY: EF's native parameter clone shares the retained query template's mutable value.
                    // Keep the actual dispatch object, but detach its buffer before Host callbacks can mutate it.
                    parameter.Value = MySqlGraphNativeParameter.SnapshotNative(parameter.Value);
                }
            }

            _envelope = _envelope.SealTyped(command.CommandText, command.CommandTimeout, parameters);
        }
    }

    /// <summary>Closes only a Graph-rejected creation and records EF's exact unmatched open reference.</summary>
    internal Exception RejectTypedCreation(
        DbCommand command,
        Exception primary
    )
    {
        var failure = AppendTypedCleanup(primary, GraphReadCleanup.Capture(command, null));
        _typedRejectedCreation = failure;

        return failure;
    }

    /// <summary>Returns only genuine native data to EF while preserving the Host's cleanup owner.</summary>
    internal DbDataReader TypedReaderResult(
        DbCommand command,
        DbDataReader result
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is not Purpose.TypedRead
                || !_active
                || _ambiguous)
            {
                return result;
            }

            ValidateProtectionCommand(command);

            if (_ambiguous
                || !_readerExecuted
                || _nativeReader is not MySqlDataReader native
                || _stage is not Stage.Completed
                || !HasOrdinaryEnvelope)
            {
                throw TypedFailure("The native point projection requires its original nonsuppressed reader.");
            }

            _typedReaderResult = ReferenceEquals(native, result)
                ? native
                : new MySqlGraphNativeReaderView(native, result, this);

            _typedReaderCommand = command;

            return _typedReaderResult;
        }
    }

    /// <summary>Closes a rejected transferred reader before the actual EF execution catch unwinds.</summary>
    internal async ValueTask<Exception> RejectTypedReaderAsync(
        DbDataReader? owner,
        Exception primary
    )
    {
        if (_envelope.Purpose is not Purpose.TypedRead
            || _envelope.Dependency is not { } relation)
        {
            return primary;
        }

        var original = _nativeReader;
        var failure = await MySqlGraphMutationCleanup
            .DisposeAsync(relation.Frame.Boundary, owner, primary)
            .ConfigureAwait(false);

        if (original is { IsClosed: false }
            && !ReferenceEquals(original, owner))
        {
            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(relation.Frame.Boundary, original, failure)
                .ConfigureAwait(false);
        }

        return failure ?? primary;
    }

    internal Exception RejectTypedReader(
        DbDataReader? owner,
        Exception primary
    )
    {
        var original = _nativeReader;
        var failure = AppendTypedCleanup(primary, GraphReadCleanup.Capture(owner, null));

        if (original is { IsClosed: false }
            && !ReferenceEquals(original, owner))
        {
            failure = AppendTypedCleanup(failure, GraphReadCleanup.Capture(original, null));
        }

        return failure;
    }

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

    internal bool OwnsTypedReader(
        DbCommand command
    ) => HasTypedReader
        && ReferenceEquals(_typedReaderCommand, command);

    internal void ObserveTypedDisposal(
        DbCommand command,
        bool suppressed
    )
    {
        if (suppressed && OwnsTypedReader(command))
        {
            _typedSuppressedDisposal = command;
        }
    }

    internal void RecordTypedReadFailure(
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

            (_typedCleanup ??= []).Add(failure);
            _typedPropagation = failure;
        }
    }

    internal void ThrowRecordedTypedFailure()
    {
        lock (_gate)
        {
            if (_typedCleanup is { Count: > 0 } failures)
            {
                _typedPropagation = failures[0];
                GraphReadCleanup.Throw(_typedPropagation);
            }
        }
    }

    private void RecordTypedIteration(
        long version,
        Exception failure
    )
    {
        lock (_gate)
        {
            if (_active
                && _version == version
                && _envelope.Purpose is Purpose.TypedRead)
            {
                RecordTypedCaught(failure);
            }
        }
    }

    private void RecordTypedCaught(
        Exception failure
    )
    {
        if (ReferenceEquals(_typedPropagation, failure))
        {
            _typedPropagation = null;
        }
        else
        {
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

    private static GraphQueryException TypedFailure(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
