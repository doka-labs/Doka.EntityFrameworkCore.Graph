namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Observes final EF transaction callbacks using rental-scoped pending state.</summary>
/// <remarks>
/// The ordinary stateless bridge is last among the transaction interceptors present at configuration.
/// It resolves this scoped observer operationally; the scoped observer is not also an injected interceptor.
/// Later Host interceptors leave birth provenance unknown instead of silently weakening that evidence.
/// Async EF callbacks below only publish synchronous lifecycle receipts or retire stale authority.
/// Their required vendor token cannot suppress those observations after a Host lifecycle event.
/// </remarks>
internal sealed class MySqlGraphHostProofTransactionObserver
    : DbTransactionInterceptor, IResettableService
{
    private readonly IServiceProvider _services;
    private PendingCompletion? _completion;

    private PendingStart? _starting;

    public MySqlGraphHostProofTransactionObserver(
        IServiceProvider services
    )
    {
        _services = services;
    }

    /// <summary>Clears pending observations; the shared scoped state owns rental participation.</summary>
    public void ResetState()
    {
        var completion = _completion;
        _completion = null;
        _starting = null;
        completion?.Authority.Retire();
    }

    /// <inheritdoc />
    public Task ResetStateAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Pool reset must retire the old epoch independently of an already-canceled request.

        ResetState();

        return Task.CompletedTask;
    }

    /// <summary>Appends the ordinary bridge once, preserving every existing Host callback and its order.</summary>
    internal static void Configure(
        DbContextOptionsBuilder options
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        var core = options.Options.FindExtension<CoreOptionsExtension>();

        if (core?.Interceptors is { } existing)
        {
            // WHY: Stop at the existing bridge instance so configuring observers cannot register it twice.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var interceptor in existing)
            {
                if (ReferenceEquals(interceptor, Bridge.Instance))
                {
                    return;
                }
            }
        }

        // WHY: EF's WithInterceptors appends its argument; copying the existing collection
        // would duplicate Host callbacks. Later Host registrations intentionally leave birth unknown.
        options.AddInterceptors(Bridge.Instance);
    }

    private bool HasSelection() => !_services.GetRequiredService<GraphHostProofScopeState>()
        .Index.IsEmpty;

    private static bool IsFinalBridge(
        DbContext context
    )
    {
        IInterceptor? last = null;
        var core = context
            .GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>();

        if (core?.Interceptors is { } interceptors)
        {
            foreach (var interceptor in interceptors)
            {
                if (interceptor is IDbTransactionInterceptor)
                {
                    last = interceptor;
                }
            }
        }

        return ReferenceEquals(last, Bridge.Instance);
    }

    /// <inheritdoc />
    public override InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result
    )
    {
        _starting = null;

        if (HasSelection())
        {
            _starting = new PendingStart(
                connection,
                eventData.TransactionId,
                !result.HasResult && eventData.Context is { } context && IsFinalBridge(context));
        }

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(TransactionStarting(connection, eventData, result));

    /// <inheritdoc />
    public override DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result
    )
    {
        var starting = _starting;
        _starting = null;

        if (connection is MySqlConnection native
            && result is MySqlTransaction
            && HasSelection())
        {
            // WHY: EF constructs eventData with the raw native result before invoking Host Started
            // hooks. A final observer can compare that identity with their final replacement result.
            var observed = starting is { Observed: true }
                && ReferenceEquals(starting.Connection, connection)
                && starting.TransactionId == eventData.TransactionId
                && ReferenceEquals(eventData.Transaction, result)
                && eventData.Context is { } context
                && IsFinalBridge(context);

            MySqlGraphSessionLease.ObserveAuthority(native, result, observed);
        }

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(TransactionStarted(connection, eventData, result));

    /// <inheritdoc />
    public override DbTransaction TransactionUsed(
        DbConnection connection,
        TransactionEventData eventData,
        DbTransaction result
    )
    {
        if (connection is MySqlConnection native
            && result is MySqlTransaction
            && HasSelection())
        {
            // WHY: A late attachment cannot reconstruct absence of earlier writes. Matching an
            // existing epoch retains its existing provenance; a new observation always stays unknown.
            MySqlGraphSessionLease.ObserveAuthority(native, result, false);
        }

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection,
        TransactionEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(TransactionUsed(connection, eventData, result));

    private InterceptionResult BeforeCompletion(
        DbTransaction transaction,
        InterceptionResult result
    )
    {
        var authority = transaction.Connection is { } connection
            ? MySqlGraphSessionLease.PeekAuthority(connection)
            : null;

        _completion = authority is null
            ? null
            : new PendingCompletion(transaction, authority);

        authority?.BeforeCompletion(transaction);

        return result;
    }

    private void Completed(
        DbTransaction transaction
    )
    {
        var pending = _completion;
        _completion = null;

        if (pending is not null
            && ReferenceEquals(pending.Transaction, transaction))
        {
            // WHY: Native completion can already null Transaction.Connection. Keep the pre-call
            // authority reference instead of discovering a different epoch from the connection later.
            pending.Authority.Retire();
        }
        else if (transaction.Connection is { } connection)
        {
            MySqlGraphSessionLease
                .PeekAuthority(connection)
                ?.Retire();
        }
    }

    /// <inheritdoc />
    public override void TransactionFailed(
        DbTransaction transaction,
        TransactionErrorEventData eventData
    )
    {
        var pending = _completion;
        _completion = null;
        var authority = true switch
        {
            _ when pending is not null && ReferenceEquals(pending.Transaction, transaction) => pending.Authority,
            _ when transaction.Connection is { } connection => MySqlGraphSessionLease.PeekAuthority(connection),
            _ => null,
        };

        authority?.TransactionFailed(transaction, eventData.Action, eventData.Exception);
    }

    /// <inheritdoc />
    public override Task TransactionFailedAsync(
        DbTransaction transaction,
        TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        TransactionFailed(transaction, eventData);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override InterceptionResult RollingBackToSavepoint(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result
    )
    {
        if (transaction.Connection is { } connection)
        {
            MySqlGraphSessionLease
                .PeekAuthority(connection)
                ?.BeforeSavepointRollback();
        }

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(RollingBackToSavepoint(transaction, eventData, result));

    /// <inheritdoc />
    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result
    ) => BeforeCompletion(transaction, result);

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(BeforeCompletion(transaction, result));

    /// <inheritdoc />
    public override InterceptionResult TransactionRollingBack(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result
    ) => BeforeCompletion(transaction, result);

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(BeforeCompletion(transaction, result));

    /// <inheritdoc />
    public override void TransactionCommitted(
        DbTransaction transaction,
        TransactionEndEventData eventData
    ) => Completed(transaction);

    /// <inheritdoc />
    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        Completed(transaction);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void TransactionRolledBack(
        DbTransaction transaction,
        TransactionEndEventData eventData
    ) => Completed(transaction);

    /// <inheritdoc />
    public override Task TransactionRolledBackAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default
    )
    {
        Completed(transaction);

        return Task.CompletedTask;
    }

    private sealed record PendingStart(
        DbConnection Connection,
        Guid TransactionId,
        bool Observed
    );

    private sealed record PendingCompletion(
        DbTransaction Transaction,
        MySqlGraphHostProofAuthority Authority
    );

    /// <summary>Resolves the actual scoped owner at the final ordinary callback, without retaining a context.</summary>
    private sealed class Bridge : DbTransactionInterceptor
    {
        internal static readonly Bridge Instance = new();

        private static MySqlGraphHostProofTransactionObserver? Resolve(
            DbContext? context
        ) => context?.GetService<MySqlGraphHostProofTransactionObserver>();

        /// <inheritdoc />
        public override InterceptionResult<DbTransaction> TransactionStarting(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result
        ) => Resolve(eventData.Context)
                ?.TransactionStarting(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionStartingAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result
        ) => Resolve(eventData.Context)
                ?.TransactionStarted(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionStartedAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override DbTransaction TransactionUsed(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result
        ) => Resolve(eventData.Context)
                ?.TransactionUsed(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionUsedAsync(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionUsedAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Resolve(eventData.Context) is { } observer)
            {
                return observer.TransactionCommitting(transaction, eventData, result);
            }

            if (transaction.Connection is { } connection)
            {
                MySqlGraphSessionLease
                    .PeekAuthority(connection)
                    ?.BeforeCompletion(transaction);
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(TransactionCommitting(transaction, eventData, result));

        /// <inheritdoc />
        public override InterceptionResult TransactionRollingBack(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Resolve(eventData.Context) is { } observer)
            {
                return observer.TransactionRollingBack(transaction, eventData, result);
            }

            if (transaction.Connection is { } connection)
            {
                MySqlGraphSessionLease
                    .PeekAuthority(connection)
                    ?.BeforeCompletion(transaction);
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(TransactionRollingBack(transaction, eventData, result));

        /// <inheritdoc />
        public override void TransactionCommitted(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionCommitted(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionCommittedAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;

        /// <inheritdoc />
        public override void TransactionRolledBack(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionRolledBack(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionRolledBackAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;

        /// <inheritdoc />
        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => Resolve(eventData.Context)
                ?.RollingBackToSavepoint(transaction, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.RollingBackToSavepointAsync(transaction, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override void TransactionFailed(
            DbTransaction transaction,
            TransactionErrorEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionFailed(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionFailedAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;
    }
}
