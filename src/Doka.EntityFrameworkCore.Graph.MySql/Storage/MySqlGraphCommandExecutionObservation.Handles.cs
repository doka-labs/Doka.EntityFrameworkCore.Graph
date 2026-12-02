namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Scopes native callback and producer ownership without creating independent protection authorities.
/// </summary>
internal sealed partial class MySqlGraphCommandExecutionObservation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns one actual producer lifetime without allocating a command wrapper.</summary>
    internal readonly struct Producer : IDisposable
    {
        private readonly MySqlGraphCommandExecutionObservation? _owner;
        private readonly long _version;

        internal Producer(
            MySqlGraphCommandExecutionObservation owner,
            long version
        )
        {
            _owner = owner;
            _version = version;
        }

        /// <summary>Checks successful native reader provenance before this actual producer ends.</summary>
        internal MySqlDataReader? SuccessfulNativeReader(
            DbCommand command,
            DbDataReader reader
        ) => _owner?.SuccessfulNativeReader(_version, command, reader);

        /// <summary>Gets only this producer's original nonsuppressed native scratch completion.</summary>
        internal int? SuccessfulNativeNonQueryCount() => _owner?.SuccessfulNativeNonQueryCount(_version);

        /// <summary>Lends the same workspace's original ADO failure without server-outcome proof.</summary>
        internal MySqlGraphNativeCommandFailure? OriginalWorkspaceFailure() => _owner?.OriginalWorkspaceFailure(
            _version);

        /// <summary>Lends only the sealed metadata producer's original actual ADO failure.</summary>
        internal MySqlGraphNativeCommandFailure? OriginalMetadataFailure() => _owner?.OriginalMetadataFailure(_version);

        /// <summary>Finishes only this actual typed point reader, preserving ordered cleanup failures.</summary>
        internal ValueTask<Exception?> FinishTypedAsync(
            Exception? primary,
            Exception? efCleanup
        ) => _owner is { } owner
            ? owner.FinishTypedAsync(_version, primary, efCleanup)
            : ValueTask.FromResult<Exception?>(
                primary
                ?? TypedFailure("The native point projection has no actual execution owner."));

        internal void RecordTypedIteration(
            Exception primary
        ) => _owner?.RecordTypedIteration(_version, primary);

        internal void BeginTypedCleanup() => _owner?.BeginTypedCleanup(_version);

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        /// <summary>Copies one genuine sealed operand without sharing the observer's array or mutable value.</summary>
        internal object CaptureProtectionInput(
            DbCommand command,
            DbDataReader reader,
            string name,
            RelationalTypeMapping mapping
        ) => _owner?.CaptureProtectionInput(_version, command, reader, name, mapping)
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native prefix has no successful owning input observation.");

        /// <inheritdoc />
        public void Dispose() => _owner?.End(_version);
    }

    /// <summary>Keeps callback provenance across suspended Host work and idempotent unwinding.</summary>
    internal readonly struct Callback : IDisposable
    {
        private readonly MySqlGraphCommandExecutionObservation? _owner;
        private readonly long _version;
        private readonly long _callbackVersion;
        private readonly Stage _stage;

        internal Callback(
            MySqlGraphCommandExecutionObservation owner,
            long version,
            long callbackVersion,
            Stage stage
        )
        {
            _owner = owner;
            _version = version;
            _callbackVersion = callbackVersion;
            _stage = stage;
        }

        /// <summary>Publishes readiness only after the complete original callback and outer guards succeed.</summary>
        internal void CompleteExecuting(
            bool suppressed
        )
        {
            if (_stage is Stage.CallbackExecuting)
            {
                _owner?.CompleteExecuting(_version, _callbackVersion, suppressed);
            }
        }

        /// <summary>
        /// Ends successful complete creation without inventing an execution or discarding its decision.
        /// </summary>
        internal void CompleteCreation()
        {
            if (_stage is Stage.CallbackCreating)
            {
                _owner?.CompleteCreation(_version, _callbackVersion);
            }
        }

        /// <summary>Allows a later command only after the entire original Executed callback succeeded.</summary>
        internal void CompleteExecuted()
        {
            if (_stage is Stage.NativeCompleted)
            {
                _owner?.CompleteCallback(_version, _callbackVersion, Stage.NativeCompleted);
            }
        }

        /// <summary>Settles a synchronous original Error/Canceled callback after successful return.</summary>
        internal void CompleteError()
        {
            if (_stage is Stage.CallbackError)
            {
                _owner?.CompleteCallback(_version, _callbackVersion, Stage.CallbackError);
            }
        }

        /// <summary>Retains a pending original Error/Canceled Task without replacing it.</summary>
        internal void HoldErrorTask(
            Task pending
        ) => _owner?.HoldErrorCallback(_version, _callbackVersion, pending);

        /// <inheritdoc />
        public void Dispose() => _owner?.EndCallback(_version, _callbackVersion);
    }
}
