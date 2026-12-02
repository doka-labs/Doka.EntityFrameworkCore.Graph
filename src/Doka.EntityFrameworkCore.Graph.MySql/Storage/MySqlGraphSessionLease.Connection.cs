namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphSessionLease
{
    /// <summary>Acquires the sole native lease for a captured rental and expected host transaction.</summary>
    internal static ValueTask<MySqlGraphSessionLease> OpenAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        CancellationToken cancellationToken
    ) => OpenCoreAsync(rental, execution, expected, null, cancellationToken);

    /// <summary>Preserves an acquisition primary while the existing outer mutation owner retains cleanup.</summary>
    internal static ValueTask<MySqlGraphSessionLease> OpenAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        IMySqlGraphLeaseFailureSink failures,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(failures);

        return OpenCoreAsync(rental, execution, expected, failures, cancellationToken);
    }

    private static async ValueTask<MySqlGraphSessionLease> OpenCoreAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        IMySqlGraphLeaseFailureSink? failures,
        CancellationToken cancellationToken
    )
    {
        rental.Validate();
        execution.Checkpoint(cancellationToken);
        var connection = rental.Context.GetService<IRelationalConnection>();
        var native = NativeConnectionFor(connection);
        var transaction = connection.CurrentTransaction;

        if (!ReferenceEquals(transaction, expected))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The host transaction changed before graph session acquisition.");
        }

        var (contextLease, connectionLease) = AcquireLeases(rental, native);

        var opened = false;
        int? openedServerThread = null;
        MySqlGraphSessionLease? scope = null;

        try
        {
            // WHY: EF counts this open reference even if the host already opened the connection.
            // Releasing precisely that reference leaves host connection ownership intact.
            await connection
                .OpenAsync(cancellationToken)
                .ConfigureAwait(false);

            opened = true;
            openedServerThread = native.ServerThread;
            scope = new MySqlGraphSessionLease(
                rental,
                connection,
                native,
                transaction,
                contextLease,
                connectionLease);

            scope.ValidateNativeTransaction(requireOriginalWrapper: true);
            execution.Checkpoint(cancellationToken);

            return scope;
        }
        catch (Exception primary)
        {
            Exception? cleanup = null;

            if (opened)
            {
                try
                {
                    if (scope is not null)
                    {
                        scope.ValidateOwnership();
                    }
                    else
                    {
                        ValidateConnection(rental, connection, native, openedServerThread);
                    }

                    await connection
                        .CloseAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception failure)
                {
                    cleanup = failure;
                }
            }

            connectionLease.Release();
            contextLease.Release();

            if (cleanup is not null)
            {
                ReportCleanup(failures, primary, cleanup);
            }

            throw;
        }
    }

    /// <summary>
    /// Acquires the context lease, then the connection lease, releasing the first if the second fails.
    /// </summary>
    private static (Lease Context, Lease Connection) AcquireLeases(
        GraphContextRental rental,
        MySqlConnection native
    )
    {
        var contextLease = s_contextLeases.GetValue(rental.Context, static _ => new Lease());
        var connectionLease = s_connectionLeases.GetValue(native, static _ => new Lease());
        contextLease.Acquire();

        try
        {
            connectionLease.Acquire();
        }
        catch
        {
            contextLease.Release();

            throw;
        }

        return (contextLease, connectionLease);
    }

    private static void ReportCleanup(
        IMySqlGraphLeaseFailureSink? failures,
        Exception primary,
        Exception cleanup
    )
    {
        if (failures is null)
        {
            // WHY: Existing reads preserve their established aggregate contract.
            throw new AggregateException(primary, cleanup);
        }

        // WHY: The mutation's existing outer facts owner can retain this independent
        // failure without turning an aggregate wrapper into the originating exception.
        failures.RecordLeaseCleanup(cleanup);
    }

    /// <summary>Validates native transaction identity, with strict EF-wrapper identity only when requested.</summary>
    internal void ValidateNativeTransaction(
        bool requireOriginalWrapper = false
    ) => ValidateTransactionIdentity(requireOriginalWrapper, includeDatabase: true);

    private void ValidateTransactionIdentity(
        bool requireOriginalWrapper,
        bool includeDatabase
    )
    {
        ValidateOwnership();

        // WHY: Native authority can survive a compatible EF wrapper change. Ordinary reads still
        // require their original wrapper; cleanup needs only the rental and physical-session guard.
        if ((includeDatabase && !StringComparer.Ordinal.Equals(NativeConnection.Database, _database))
            || (requireOriginalWrapper && !ReferenceEquals(Connection.CurrentTransaction, Transaction))
            || (!requireOriginalWrapper
                && !ReferenceEquals(Connection.CurrentTransaction?.GetDbTransaction(), NativeTransaction))
            || (NativeTransaction is not null && !ReferenceEquals(NativeTransaction.Connection, NativeConnection)))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The host connection, transaction or physical session changed during graph execution.");
        }
    }

    /// <summary>Closes the one EF open reference while retaining both operation gates for final publication.</summary>
    /// <remarks>
    /// Await an explicit close before another close or disposal. Its callbacks cannot await this same
    /// close through the owner. This serialized lifetime contract does not authorize concurrent DbContext work.
    /// </remarks>
    internal Task CloseOpenReferenceAsync()
    {
        if (_closeState is CloseState.NotStarted)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        return CloseOpenReferenceCoreAsync();
    }

    private Task CloseOpenReferenceCoreAsync()
    {
        ValidateSerializedClose();

        if (_closeState is CloseState.NotStarted)
        {
            // WHY: EF can invoke a host interceptor before returning its close Task. During that
            // interval another cleanup must not observe a completed attempt or release these gates.
            _closeState = CloseState.Starting;

            try
            {
                ValidateConnection(_rental, Connection, NativeConnection, _serverThread);
                _closeTask = Connection.CloseAsync();
                _closeState = CloseState.Published;
            }
            catch
            {
                // WHY: A failed attempt must not decrement a replacement rental on a later cleanup call.
                _closeState = CloseState.Failed;

                throw;
            }
        }

        // WHY: Reuse only completed explicit close outcomes. Awaiting an incomplete close here can
        // self-await when its asynchronous EF callback calls Close/Dispose on this same owner.
        return _closeTask ?? Task.CompletedTask;
    }

    private void ValidateSerializedClose()
    {
        // WHY: Check both the synchronous startup gap and EF's published asynchronous task before
        // mutating disposal ownership or entering the gate-release finally. A callback may have awaited.
        if (_closeState is CloseState.Starting
            || _closeTask is { IsCompleted: false })
        {
            throw new InvalidOperationException(
                "Await the explicit native close before closing or disposing this graph lease again.");
        }
    }

    /// <summary>Checks the original rental and physical session without requiring an EF wrapper.</summary>
    internal void ValidateOwnership()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateConnection(_rental, Connection, NativeConnection, _serverThread);
    }

    /// <summary>Qualifies the existing native provider connection without opening it.</summary>
    internal static MySqlConnection NativeConnectionFor(
        IRelationalConnection connection

        // WHY: The type pattern binds the checked value directly; an 'as' cast would hide the type test.
        // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
    ) => connection.DbConnection is MySqlConnection native
        ? native
        : throw new GraphQueryException(
            GraphQueryFailureReason.ProviderMismatch,
            "The Doka graph adapter requires its native MySQL connection.");

    private static void ValidateConnection(
        GraphContextRental rental,
        IRelationalConnection connection,
        MySqlConnection native,
        int? serverThread
    )
    {
        rental.Validate();

        if (!ReferenceEquals(connection.DbConnection, native)
            || native.State is not ConnectionState.Open
            || (serverThread is { } original && native.ServerThread != original))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The original host rental or physical session no longer belongs to this graph operation.");
        }
    }

    /// <summary>Tracks the one close attempt around publication of EF's asynchronous completion.</summary>
    private enum CloseState : byte
    {
        NotStarted,
        Starting,
        Published,
        Failed,
    }
}
