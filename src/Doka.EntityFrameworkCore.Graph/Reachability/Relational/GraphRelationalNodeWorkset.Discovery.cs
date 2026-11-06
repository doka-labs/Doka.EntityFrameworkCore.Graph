namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalNodeWorkset<TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Records the seed once; its discovery range is the first native frontier.</summary>
    private async ValueTask SeedDiscoveryAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        await AppendDiscoveryAsync(new[] { key }, cancellationToken)
            .ConfigureAwait(false);

        _roundEnd = _sequence;
        _roundAdded = 0;
    }

    /// <summary>Admits each complete native identity once without making a second frontier copy.</summary>
    private async ValueTask<long> AppendDiscoveryAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var scopeCount = ScopeParameters()
            .Count;

        var nativeCapacity = (_dialect.MaximumParameters(_session) - scopeCount - 2) / (_key.Components.Count + 1);

        if (nativeCapacity <= 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "One complete discovery input exceeds the native command parameter capacity.");
        }

        long total = 0;

        for (var offset = 0; offset < keys.Length;)
        {
            var count = Math.Min(Math.Min(128, nativeCapacity), keys.Length - offset);

            if (Execution.RemainingRetainedRecords is { } remaining)
            {
                var available = (int)Math.Min(count, Math.Max(0, remaining - 1));

                if (available == 0)
                {
                    if (!await AlreadyVisitedAsync(keys.Slice(offset, count), cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                    }

                    offset += count;

                    continue;
                }

                count = available;
            }

            Execution.Retain((long)count + 1);
            _retained = checked(_retained + count);

            try
            {
                var parameters = ScopeParameters();
                var input = Inputs(keys.Slice(offset, count), parameters);
                var columns = Columns();
                var ranked = "SELECT "
                    + Quote("inputs")
                    + ".*, ROW_NUMBER() OVER (PARTITION BY "
                    + Join(KeyColumns())
                    + " ORDER BY "
                    + Quote("Sequence")
                    + ") AS "
                    + Quote("DiscoveryRank")
                    + " FROM ("
                    + input
                    + ") AS "
                    + Quote("inputs");

                var selected = columns.Select(column => column == "Sequence" || column.StartsWith('K')
                    ? Quote("candidate") + "." + Quote(column)
                    : ParameterName(column));

                // WHY: Native partition/equality retains the qualified collation. A CLR HashSet would
                // change identity, and discovery ordinals describe rounds without becoming node identity.
                await ExecuteAsync(
                        "INSERT INTO "
                        + _visited.Address
                        + " ("
                        + Join(columns)
                        + ") SELECT "
                        + string.Join(", ", selected)
                        + " FROM ("
                        + ranked
                        + ") AS "
                        + Quote("candidate")
                        + " WHERE "
                        + Quote("DiscoveryRank")
                        + " = 1 AND NOT EXISTS (SELECT 1 FROM "
                        + _visited.Address
                        + " AS "
                        + Quote("seen")
                        + " WHERE "
                        + Scope("seen")
                        + " AND "
                        + EqualKeys("seen", "candidate")
                        + ")",
                        parameters,
                        affected =>
                        {
                            if (affected < 0
                                || affected > count)
                            {
                                throw new GraphQueryException(
                                    GraphQueryFailureReason.QualificationUndetermined,
                                    "The canonical discovery relation returned an impossible admission count.");
                            }

                            _visited.Count = checked(_visited.Count + affected);
                            _roundAdded = checked(_roundAdded + affected);
                            total = checked(total + affected);
                            var unused = count - affected;
                            Execution.Release(unused);
                            _retained -= unused;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                Execution.Release(1);
            }

            offset += count;
        }

        return total;
    }
}
