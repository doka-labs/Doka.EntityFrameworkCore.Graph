namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retires an existing epoch on connection lifetime notifications without discovering a model.</summary>
/// <remarks>EF may dispose its transaction before Closing; detach and raw ADO still need next-use checks.</remarks>
internal sealed class MySqlGraphHostProofConnectionObserver : DbConnectionInterceptor
{
    // WHY: Connection lifecycle notifications must revoke stale authority even when their request is canceled.
    private static void Retire(
        DbConnection connection
    ) => MySqlGraphSessionLease
        .PeekAuthority(connection)
        ?.Retire();

    /// <inheritdoc />
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    )
    {
        Retire(connection);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken
    ) =>
        ValueTask.FromResult(ConnectionOpening(connection, eventData, result));

    /// <inheritdoc />
    public override InterceptionResult ConnectionClosing(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    )
    {
        Retire(connection);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> ConnectionClosingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    ) =>
        ValueTask.FromResult(ConnectionClosing(connection, eventData, result));

    /// <inheritdoc />
    public override InterceptionResult ConnectionDisposing(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    )
    {
        Retire(connection);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult> ConnectionDisposingAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    ) =>
        ValueTask.FromResult(ConnectionDisposing(connection, eventData, result));

    /// <inheritdoc />
    public override void ConnectionClosed(
        DbConnection connection,
        ConnectionEndEventData eventData
    ) =>
        Retire(connection);

    /// <inheritdoc />
    public override Task ConnectionClosedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData
    )
    {
        Retire(connection);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void ConnectionDisposed(
        DbConnection connection,
        ConnectionEndEventData eventData
    ) =>
        Retire(connection);

    /// <inheritdoc />
    public override Task ConnectionDisposedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData
    )
    {
        Retire(connection);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void ConnectionFailed(
        DbConnection connection,
        ConnectionErrorEventData eventData
    ) =>
        Retire(connection);

    /// <inheritdoc />
    public override Task ConnectionFailedAsync(
        DbConnection connection,
        ConnectionErrorEventData eventData,
        CancellationToken cancellationToken
    )
    {
        Retire(connection);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void ConnectionCanceled(
        DbConnection connection,
        ConnectionEndEventData eventData
    ) =>
        Retire(connection);

    /// <inheritdoc />
    public override Task ConnectionCanceledAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken
    )
    {
        Retire(connection);

        return Task.CompletedTask;
    }
}
