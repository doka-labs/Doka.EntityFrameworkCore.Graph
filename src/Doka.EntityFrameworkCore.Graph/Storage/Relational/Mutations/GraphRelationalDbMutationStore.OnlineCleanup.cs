namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override async ValueTask<int?> TryDeleteRetiredPageAsync(
        GraphSourceDescriptor source,
        ulong generation,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximum, GraphAdjacencyMaintenance.OnlineBatchSize);
        var table = Table(source);

        // WHY: Preserve the individual admission sequence under finite budgets. Keep a single statement
        // inside the portable parameter envelope even for composite locators on compact layouts.
        if (Execution.RemainingRetainedRecords is not null
            || Execution.RemainingTransitions is not null
            || table.Locator.Count * maximum > 999)
        {
            return null;
        }

        Validate(cancellationToken);
        RequireSource(source);
        RequireProtection();
        var command = Lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        var predicates = new List<string>(maximum);
        var scope = GraphRelationalAdjacencyState.Scope(this, source, generation);

        await foreach (var row in ReadRowsAsync(source, null, null, scope, cancellationToken, maximum)

            // WHY: ReadRowsAsync already receives the same token.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            {
                // WHY: Each protected locator needs the same native guard and rollback evidence as an
                // individual delete. Only the physical command combines these distinct primary keys.
                await PrepareBeforeAsync(row, cancellationToken, deleting: true)
                    .ConfigureAwait(false);

                await GraphRelationalVersions
                    .PrepareDeleteAsync(this, row, cancellationToken)
                    .ConfigureAwait(false);

                var locator = table.AddressValues(row);
                await CaptureBeforeAsync(source, locator, row.Values, cancellationToken)
                    .ConfigureAwait(false);

                predicates.Add($"({table.Match(command, locator)})");
            }
        }

        if (predicates.Count == 0)
        {
            return 0;
        }

        command.CommandText = _dialect.DeleteCountSql(table.Address, string.Join(" OR ", predicates));
        var removed = await ExecuteEffectCountAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (removed != predicates.Count)
        {
            throw Invariant("A retired adjacency page did not remove exactly its protected primary keys.");
        }

        return removed;
    }
}
