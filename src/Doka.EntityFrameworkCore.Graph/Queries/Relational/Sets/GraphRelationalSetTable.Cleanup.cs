namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetTable
{
    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        Exception? failure = null;

        // WHY: Release acknowledged ownership after forward cancellation, using only the
        // Host/native per-command timeout rather than a hidden aggregate cleanup deadline.
        var cleanupCancellationToken = CancellationToken.None;

        foreach (var role in _roles.Reverse())
        {
            try
            {
                var state = role.Value;

                if (!Installed
                    && state.Creation.WasRolledBack(_session, _dialect))
                {
                    // WHY: Only successful rollback of the same actual marker proves that this
                    // native transactional CREATE disappeared. Objects created before it still need DROP.
                    _session.ValidateCleanup(cleanupCancellationToken);

                    continue;
                }

                if (Installed)
                {
                    var predicate = ScopePredicate();
                    await ExecuteChangedAsync(
                            $$"""DELETE FROM {{role.Key}} WHERE {{predicate}}""",
                            ScopeParameters(),
                            new GraphRelationalWorkspacePopulation(role.Key, predicate, state.Count, null, false),
                            null,
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
                else
                {
                    await ExecuteAsync(
                            _dialect.DropTemporaryTableSql(role.Key),
                            ScopeParameters(),
                            null,
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception error)
            {
                failure = failure is null
                    ? error
                    : new AggregateException(failure, error);
            }
        }

        if (Installed && (_ownerClaimed || _ownerUncertain))
        {
            try
            {
                var owner = _binding.Descriptor.Workset.Model.FindEntityType(
                    _binding.Descriptor.Workset.OwnerEntityName)!;

                var address = _sql.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
                await ExecuteAsync(
                        $$"""DELETE FROM {{address}} WHERE {{ScopePredicate()}}""",
                        ScopeParameters(),
                        null,
                        cleanupCancellationToken,
                        cleanup: true)
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = failure is null
                    ? error
                    : new AggregateException(failure, error);
            }
        }

        _disposed = true;
        _roles.Clear();
        _knownRoots.Clear();
        failure = GraphReadCleanup.Release(_execution, _retained + 1, failure);
        _retained = 0;
        GraphReadCleanup.Throw(failure);
    }
}
