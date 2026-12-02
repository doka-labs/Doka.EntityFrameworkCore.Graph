namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalNodeWorkset<TNodeKey>
    where TNodeKey : notnull
{
    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        Exception? failure = null;

        // WHY: Required cleanup outlives forward cancellation. Each command retains the
        // Host/native timeout; Graph must not add an aggregate wallclock deadline.
        var cleanupCancellationToken = CancellationToken.None;

        for (var index = _roles.Count - 1; index >= 0; index--)
        {
            var role = _roles[index];

            try
            {
                if (!Installed
                    && role.Creation.WasRolledBack(_session, _dialect))
                {
                    _session.ValidateCleanup(cleanupCancellationToken);

                    continue;
                }

                if (Installed)
                {
                    var predicate = Scope();
                    await ExecuteChangedAsync(
                            $$"""DELETE FROM {{role.Address}} WHERE {{predicate}}""",
                            ScopeParameters(),
                            new GraphRelationalWorkspacePopulation(
                                role.Address,
                                predicate,
                                role.Count,
                                role.Count,
                                false),
                            affected => RequireCount(affected, role.Count),
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
                else
                {
                    await ExecuteAsync(
                            _dialect.DropTemporaryTableSql(role.Address),
                            ScopeParameters(),
                            null,
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception error)
            {
                failure = Combined(failure, error);
            }
        }

        if (_ownerClaimed)
        {
            try
            {
                await ExecuteAsync(
                        $$"""DELETE FROM {{_owner}} WHERE {{Scope()}}""",
                        ScopeParameters(),
                        affected => RequireCount(affected, 1),
                        cleanupCancellationToken,
                        cleanup: true)
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = Combined(failure, error);
            }
        }

        FinishCleanup(failure);
    }

    private static Exception Combined(
        Exception? failure,
        Exception error
    ) => failure is null
        ? error
        : new AggregateException(failure, error);

    /// <summary>
    /// Releases the workspace's retained records and requires a Host abort after any cleanup failure.
    /// </summary>
    private void FinishCleanup(
        Exception? failure
    )
    {
        if (_uncertainOwner || _uncertainTemporary)
        {
            failure = Combined(
                failure,
                new GraphQueryException(
                    GraphQueryFailureReason.CleanupRequiresHostAbort,
                    "A private workspace creation has no completion receipt; the Host must abort its work unit."));
        }

        _disposed = true;
        _roles.Clear();
        _facts.Clear();
        Array.Clear(_graphParts);
        failure = GraphReadCleanup.Release(Execution, _retained + 1, failure);
        _retained = 0;

        if (failure is not null)
        {
            var boundary = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Native pair-frontier cleanup failed; the Host must abort before continuing.");

            GraphReadCleanup.Throw(new AggregateException(boundary, failure));
        }
    }
}
