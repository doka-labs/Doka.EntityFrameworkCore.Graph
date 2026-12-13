namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override async Task<bool?> TryPopulateOnlinePageAsync(
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        // WHY: Do not replace a finite retained-state admission sequence with a larger page reservation.
        if (Execution.RemainingRetainedRecords is not null
            || SetPopulation() is not { } plan)
        {
            return null;
        }

        const int maximum = GraphAdjacencyMaintenance.OnlineBatchSize;
        var originals = new List<GraphRelationalMutationRow>(maximum);

        try
        {
            await foreach (var original in ReadOnlineMissingRowsAsync(
                    plan.OriginalSource,
                    generation,
                    maximum,
                    cancellationToken)

                // WHY: ReadOnlineMissingRowsAsync already receives the same token.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                originals.Add(original);
            }

            if (originals.Count == 0)
            {
                return true;
            }

            var originalTable = Table(plan.OriginalSource);

            foreach (var role in plan.Roles)
            {
                var metadata = plan.Metadata(role);
                var source = GraphRelationalMutationPhysicalSources.Get(Binding.Descriptor, metadata);
                var table = Table(source);
                var command = Lease.CreateCommand(string.Empty, cancellationToken);
                await using var commandDisposal = command.ConfigureAwait(false);
                var scope = table.Bind(command, metadata.FindProperty("S0")!, GraphKey.UntypedValue);
                var target = table.Bind(command, metadata.FindProperty("Generation")!, generation);
                var selection = plan.PageSelection(
                    originals.Count,
                    (index, property) => originalTable.Bind(
                        command,
                        property,
                        originals[index]
                            .Value(property)));

                command.CommandText = plan.InsertSql(role, scope, target, selection);
                await PopulationEffectAsync(command, cancellationToken)
                    .ConfigureAwait(false);

                command.CommandText = plan.PageReadbackSql(role, scope, target, selection);
                await CaptureOnlineInsertsAsync(source, command, originals.Count, cancellationToken)
                    .ConfigureAwait(false);

                UnverifiedDispatch = false;
            }

            return originals.Count < maximum;
        }
        finally
        {
            // WHY: Each detached row owns its retained-state reservations until all roles consume the page.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                originals[index]
                    .Dispose();
            }
        }
    }

    /// <summary>Journals the actual inserted locators without copying a whole graph for each online page.</summary>
    private async Task CaptureOnlineInsertsAsync(
        GraphSourceDescriptor source,
        DbCommand command,
        int expected,
        CancellationToken cancellationToken
    )
    {
        var key = source.Metadata.FindPrimaryKey()!.Properties;
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);
        var count = 0;

        while (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            if (++count > expected
                || reader.FieldCount != key.Count)
            {
                throw Invariant("Online population returned an unexpected locator shape or multiplicity.");
            }

            // WHY: Each native key component carries the CLR type of its own mapped property.
            var locator = new Dictionary<IProperty, object?>(key.Count);
            for (var index = 0; index < key.Count; index++)
            {
                locator.Add(key[index], GraphRelationalMappedReader.ReadValue(reader, index, key[index]));
            }

            // WHY: The protected anti-join selected absent target rows. This page is the first effect
            // of its own Build phase and the role's primary key prevents duplicate successful inserts.
            RecordBefore(new BeforeImage(source, locator, null, Execution));
        }

        if (count != expected
            || await reader
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            throw Invariant("Online population lost a stored adjacency witness or returned an extra result.");
        }

        Validate(cancellationToken);
    }
}
