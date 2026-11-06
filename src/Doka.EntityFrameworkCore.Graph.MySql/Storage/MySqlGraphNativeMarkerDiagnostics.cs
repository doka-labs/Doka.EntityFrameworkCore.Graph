using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Identifies only the explicit native Scope marker action currently being observed.</summary>
internal enum MySqlGraphNativeMarkerAction : byte
{
    Create,
    Rollback,
    Release,
}

/// <summary>Preserves final Host transaction aggregates while observing explicitly lent Graph markers.</summary>
/// <remarks>Ordinary diagnostics retain their actual aggregate, results and asynchronous ownership.</remarks>
internal sealed class MySqlGraphNativeMarkerDiagnostics
    : IGraphHostProofTransactionDiagnostics
{
    private readonly IServiceProvider _services;
    private MarkerCall? _call;

    private IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>? _original;

    public MySqlGraphNativeMarkerDiagnostics(
        IServiceProvider services
    )
    {
        _services = services;
    }

    /// <inheritdoc />
    public IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> Original => _original ??=
        GraphHostProofServiceRegistration
            .Original<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>(_services);

    /// <inheritdoc />
    public ILoggingOptions Options => Original.Options;

    /// <inheritdoc />
    public LoggingDefinitions Definitions => Original.Definitions;

    /// <inheritdoc />
    public ILogger Logger => Original.Logger;

    /// <inheritdoc />
    public DiagnosticSource DiagnosticSource => Original.DiagnosticSource;

    /// <inheritdoc />
    public IDbContextLogger DbContextLogger => Original.DbContextLogger;

    /// <inheritdoc />
    public IInterceptors? Interceptors => Original.Interceptors;

    /// <inheritdoc />
    public bool ShouldLogSensitiveData() => Original.ShouldLogSensitiveData();

    /// <inheritdoc />
    public bool ShouldLog(
        EventDefinitionBase definition
    ) => Original.ShouldLog(definition);

    /// <inheritdoc />
    public void DispatchEventData(
        EventDefinitionBase definition,
        EventData eventData,
        bool diagnosticSourceEnabled,
        bool simpleLogEnabled
    ) =>
        Original.DispatchEventData(definition, eventData, diagnosticSourceEnabled, simpleLogEnabled);

    /// <inheritdoc />
    public bool NeedsEventData(
        EventDefinitionBase definition,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    ) =>
        Original.NeedsEventData(definition, out diagnosticSourceEnabled, out simpleLogEnabled);

    /// <inheritdoc />
    public bool NeedsEventData<TInterceptor>(
        EventDefinitionBase definition,
        out TInterceptor? interceptor,
        out bool diagnosticSourceEnabled,
        out bool simpleLogEnabled
    )
        where TInterceptor : class, IInterceptor
    {
        var needed = Original.NeedsEventData(
            definition,
            out interceptor,
            out diagnosticSourceEnabled,
            out simpleLogEnabled);

        var call = Volatile.Read(ref _call);

        if (call is null
            || typeof(TInterceptor) != typeof(IDbTransactionInterceptor))
        {
            return needed;
        }

        // WHY: EF has already aggregated every injected and Host interceptor here. Wrapping this
        // final result preserves later Host registrations and observes their final suppression.
        interceptor = (TInterceptor)(object)new Forwarder(interceptor as IDbTransactionInterceptor, call);

        return true;
    }

    /// <summary>Lends one actual Scope marker invocation without creating transaction or model state.</summary>
    internal MarkerCall Observe(
        MySqlGraphMutationScope scope,
        MySqlGraphNativeMarkerAction action
    )
    {
        scope.Lease.ValidateNativeTransaction();
        var call = new MarkerCall(this, scope, action);

        if (Interlocked.CompareExchange(ref _call, call, null) is not null)
        {
            throw new InvalidOperationException("Await the actual native marker before observing another call.");
        }

        return call;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) =>
        new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Owns final aggregate evidence for exactly one synchronous or asynchronous marker call.</summary>
    internal sealed class MarkerCall : IDisposable
    {
        private readonly MySqlGraphNativeMarkerAction _action;
        private readonly MySqlGraphNativeMarkerDiagnostics _owner;
        private readonly MySqlGraphMutationScope _scope;
        private readonly DbTransaction _transaction;
        private readonly Guid _transactionId;
        private bool _beforeCompleted;
        private bool _callbackActive;
        private bool _completed;
        private bool _disposed;
        private bool _failed;
        private bool _suppressed;

        internal MarkerCall(
            MySqlGraphNativeMarkerDiagnostics owner,
            MySqlGraphMutationScope scope,
            MySqlGraphNativeMarkerAction action
        )
        {
            _owner = owner;
            _scope = scope;
            _action = action;
            _transaction = scope.Lease.NativeTransaction
                ?? throw Invariant("A native marker requires its existing actual transaction.");

            _transactionId = scope.Lease.Connection.CurrentTransaction?.TransactionId
                ?? throw Invariant("The original marker transaction wrapper is unavailable.");
        }

        /// <summary>Ends only this original marker loan; failed evidence can never be reused.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Interlocked.CompareExchange(ref _owner._call, null, this);
        }

        internal Callback Before(
            MySqlGraphNativeMarkerAction action,
            DbTransaction transaction,
            TransactionEventData eventData,
            bool after
        )
        {
            if (_disposed
                || _failed
                || _callbackActive
                || action != _action
                || !ReferenceEquals(transaction, _transaction)
                || eventData.TransactionId != _transactionId
                || (after && (!_beforeCompleted || _suppressed))
                || (!after && _beforeCompleted))
            {
                _failed = true;

                return default;
            }

            _callbackActive = true;

            return new Callback(this, after);
        }

        private void Complete(
            bool after,
            bool suppressed
        )
        {
            if (!_callbackActive
                || _failed
                || _disposed)
            {
                return;
            }

            _scope.Lease.ValidateNativeTransaction();

            if (after)
            {
                _completed = _beforeCompleted && !_suppressed;
            }
            else
            {
                _suppressed = suppressed;
                _beforeCompleted = true;
            }
        }

        /// <summary>Requires actual nonsuppressed completion after every original callback succeeded.</summary>
        internal void RequireCompleted()
        {
            _scope.Lease.ValidateNativeTransaction();

            if (_disposed
                || _failed
                || _callbackActive
                || !_beforeCompleted
                || _suppressed
                || !_completed)
            {
                throw Invariant("The actual native marker did not complete through its final Host aggregate.");
            }
        }

        /// <summary>Tracks the actual Host callback lifetime, including suspended work.</summary>
        internal readonly struct Callback : IDisposable
        {
            private readonly MarkerCall? _owner;
            private readonly bool _after;

            public Callback(
                MarkerCall? owner,
                bool after
            )
            {
                _owner = owner;
                _after = after;
            }

            internal void CompleteBefore(
                bool suppressed
            )
            {
                if (!_after)
                {
                    _owner?.Complete(false, suppressed);
                }
            }

            internal void CompleteAfter()
            {
                if (_after)
                {
                    _owner?.Complete(true, false);
                }
            }

            /// <inheritdoc />
            public void Dispose()
            {
                if (_owner is not null)
                {
                    _owner._callbackActive = false;
                }
            }
        }
    }

    /// <summary>Delegates every transaction method; only the actual marker callbacks collect evidence.</summary>
    private sealed class Forwarder : DbTransactionInterceptor
    {
        private readonly MarkerCall _call;

        private readonly IDbTransactionInterceptor _inner;

        public Forwarder(
            IDbTransactionInterceptor? inner,
            MarkerCall call
        )
        {
            _call = call;
            _inner = inner ?? Empty.Instance;
        }

        /// <inheritdoc />
        public override InterceptionResult<DbTransaction> TransactionStarting(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result
        ) =>
            _inner.TransactionStarting(connection, eventData, result);

        /// <inheritdoc />
        public override DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result
        ) =>
            _inner.TransactionStarted(connection, eventData, result);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionStartingAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionStartedAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override DbTransaction TransactionUsed(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result
        ) =>
            _inner.TransactionUsed(connection, eventData, result);

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionUsedAsync(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionUsedAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) =>
            _inner.TransactionCommitting(transaction, eventData, result);

        /// <inheritdoc />
        public override void TransactionCommitted(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) =>
            _inner.TransactionCommitted(transaction, eventData);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionCommittedAsync(transaction, eventData, cancellationToken);

        /// <inheritdoc />
        public override InterceptionResult TransactionRollingBack(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) =>
            _inner.TransactionRollingBack(transaction, eventData, result);

        /// <inheritdoc />
        public override void TransactionRolledBack(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) =>
            _inner.TransactionRolledBack(transaction, eventData);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionRollingBackAsync(transaction, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionRolledBackAsync(transaction, eventData, cancellationToken);

        /// <inheritdoc />
        public override InterceptionResult CreatingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.CreatingSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void CreatedSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.CreatedSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.CreatingSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Create,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.CreatedSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.RollingBackToSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void RolledBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.RolledBackToSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.RollingBackToSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task RolledBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Rollback,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.RolledBackToSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override InterceptionResult ReleasingSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: false);

            using (observation)
            {
                var resultValue = _inner.ReleasingSavepoint(transaction, eventData, result);
                observation.CompleteBefore(resultValue.IsSuppressed);

                return resultValue;
            }
        }

        /// <inheritdoc />
        public override void ReleasedSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: true);

            using (observation)
            {
                _inner.ReleasedSavepoint(transaction, eventData);
                observation.CompleteAfter();
            }
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: false);

            try
            {
                var pending = _inner.ReleasingSavepointAsync(transaction, eventData, result, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    var resultValue = pending.Result;
                    observation.CompleteBefore(resultValue.IsSuppressed);
                    observation.Dispose();

                    return ValueTask.FromResult(resultValue);
                }

                return BeforeAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken
        )
        {
            var observation = _call.Before(
                MySqlGraphNativeMarkerAction.Release,
                transaction,
                eventData,
                after: true);

            try
            {
                var pending = _inner.ReleasedSavepointAsync(transaction, eventData, cancellationToken);

                if (pending.IsCompletedSuccessfully)
                {
                    observation.CompleteAfter();
                    observation.Dispose();

                    return pending;
                }

                return AfterAsync(pending, observation);
            }
            catch
            {
                observation.Dispose();

                throw;
            }
        }

        /// <inheritdoc />
        public override void TransactionFailed(
            DbTransaction transaction,
            TransactionErrorEventData eventData
        ) =>
            _inner.TransactionFailed(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken
        ) =>
            _inner.TransactionFailedAsync(transaction, eventData, cancellationToken);

        private static async ValueTask<InterceptionResult> BeforeAsync(
            ValueTask<InterceptionResult> pending,
            MarkerCall.Callback observation
        )
        {
            // WHY: The issued savepoint callback and its before-receipt must settle together; cancellation cannot
            // detach
            // the native marker acknowledgement.

            using (observation)
            {
                var result = await pending.ConfigureAwait(false);
                observation.CompleteBefore(result.IsSuppressed);

                return result;
            }
        }

        private static async Task AfterAsync(
            Task pending,
            MarkerCall.Callback observation
        )
        {
            // WHY: The callback may acknowledge a completed native marker; retire its after-receipt even when forward
            // cancellation has arrived.

            using (observation)
            {
                await pending.ConfigureAwait(false);
                observation.CompleteAfter();
            }
        }

        private sealed class Empty : DbTransactionInterceptor
        {
            internal static readonly Empty Instance = new();
        }
    }
}
