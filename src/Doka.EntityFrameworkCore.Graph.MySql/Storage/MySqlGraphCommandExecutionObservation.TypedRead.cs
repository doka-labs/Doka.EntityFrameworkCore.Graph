namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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

            // WHY: The sealed text must be the dispatched one. The interceptor would otherwise change it after the seal.
            MySqlGraphExactSortInterceptor.Apply(command, _lease.Context);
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

    internal bool OwnsTypedReader(
        DbCommand command
    ) => HasTypedReader && ReferenceEquals(_typedReaderCommand, command);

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

    private static GraphQueryException TypedFailure(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
