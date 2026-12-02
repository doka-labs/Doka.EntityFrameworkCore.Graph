namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        // WHY: Required cleanup outlives forward cancellation. Every DELETE/DROP keeps
        // the Host/native per-command timeout, without another aggregate wallclock budget.
        try
        {
            if (_installed)
            {
                if (_ownerClaimed)
                {
                    foreach (var table in _roles.Keys.Reverse())
                    {
                        try
                        {
                            await _context
                                .ExecuteCleanupAsync(
                                    $$"""DELETE FROM {{table}} WHERE {{ScopePredicate()}}""",
                                    ScopeParameters(),
                                    CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        catch (Exception exception)
                        {
                            failure = failure is null
                                ? exception
                                : GraphReadCleanup.Combine(failure, exception);
                        }
                    }

                    try
                    {
                        var removed = await _context
                            .ExecuteCleanupAsync(
                                $$"""DELETE FROM {{_ownerAddress}} WHERE {{ScopePredicate()}}""",
                                ScopeParameters(),
                                CancellationToken.None)
                            .ConfigureAwait(false);

                        if (removed != 1)
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.CleanupRequiresHostAbort,
                                "The actual installed result owner changed before cleanup.");
                        }
                    }
                    catch (Exception exception)
                    {
                        failure = failure is null
                            ? exception
                            : GraphReadCleanup.Combine(failure, exception);
                    }
                }

                if (_ownerUncertain)
                {
                    failure = UnknownOwner(failure);
                }
            }
            else
            {
                try
                {
                    // WHY: Forward cancellation cannot abandon owned native scratch. The
                    // original Host command policy supplies each DROP's timeout.
                    await _workspace
                        .CleanupAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            }
        }
        finally
        {
            ReleaseRetained();
        }

        if (failure is not null)
        {
            throw CleanupFailure(failure);
        }
    }

    private static Exception UnknownOwner(
        Exception? failure
    )
    {
        var unknown = new GraphQueryException(
            GraphQueryFailureReason.CleanupRequiresHostAbort,
            "Installed result ownership is unknown; the Host must abort its work unit.");

        return failure is null
            ? unknown
            : GraphReadCleanup.Combine(failure, unknown);
    }

    private void ReleaseRetained()
    {
        Session.Execution.Release(
            _retained
            + 1
            + (_ownerReserved
                ? 1
                : 0));

        _retained = 0;
        _ownerReserved = false;
    }

    private AggregateException CleanupFailure(
        Exception failure
    )
    {
        var state = new GraphQueryException(
            GraphQueryFailureReason.CleanupRequiresHostAbort,
            "Operation-result cleanup failed; the Host must abort the current work unit.")
        {
            Data =
            {
                ["RequiresHostAbort"] = true,
                ["RequiresSessionDiscard"] = !_installed
                    || Session.Connection.DbConnection.State is not ConnectionState.Open,
            },
        };

        return new AggregateException(state, failure);
    }
}
