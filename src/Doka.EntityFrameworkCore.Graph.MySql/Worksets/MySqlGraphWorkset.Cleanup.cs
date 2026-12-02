namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    protected abstract Task CleanupAsync(
        CancellationToken cancellationToken
    );

    protected async ValueTask<int> CleanupCommandAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        // WHY: Required cleanup must bypass the operation's canceled or exhausted execution checkpoint.
        return await Storage
            .ExecuteCleanupAsync(sql, parameters, cancellationToken)
            .ConfigureAwait(false);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            // WHY: Cleanup is independent of forward cancellation and uses the existing
            // Host/native command timeout without a second aggregate deadline.
            await CleanupAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            RequiresHostAbort = true;
            RequiresSessionDiscard = Temporary || Session.Connection.DbConnection.State is not ConnectionState.Open;
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Graph workset cleanup failed; the host must abort its work unit before continuing.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = RequiresHostAbort,
                    ["RequiresSessionDiscard"] = RequiresSessionDiscard,
                },
            };

            throw new AggregateException(state, failure);
        }
        finally
        {
            Session.Execution.Release(
                _visitedCount
                + (DiscoveryRounds
                    ? 0
                    : _currentCount + _nextCount)
                + _pendingUnits
                + 1);

            _visitedCount = 0;
            _currentCount = 0;
            _nextCount = 0;
            _pendingUnits = 0;
        }
    }

    private void EnsureLive(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_failed)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A failed native workset must be cleaned before the host continues.");
        }

        Session.Validate(cancellationToken);
    }
}
