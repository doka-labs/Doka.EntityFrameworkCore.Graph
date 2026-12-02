namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalTemporalWritePlan
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task RecurrencesAsync(
        GraphSourceDescriptor source,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken cancellationToken
    )
    {
        await foreach (var row in GraphTemporalRows
            .ReadOwnedAsync(_store, source, _owner, cancellationToken)

            // WHY: ReadOwnedAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            {
                if (operation is GraphAvailabilityMutationOperation.Replace)
                {
                    var clear = source
                        .Roles
                        .Where(role => role.Kind is GraphRoleKind.RecurrenceClear)
                        .ToArray();

                    if (clear.Any(role => (role.Flags & GraphRoleFlags.DeleteOnClear) != 0))
                    {
                        await DeleteExceptionsAsync(row, true, cancellationToken)
                            .ConfigureAwait(false);

                        Add(source, row, null);
                    }
                    else if (clear.Length != 0)
                    {
                        await DeleteExceptionsAsync(row, false, cancellationToken)
                            .ConfigureAwait(false);

                        var assignments = new Dictionary<IProperty, object?>();

                        foreach (var assignment in clear)
                        {
                            Put(assignments, assignment, assignment.Constant!.Value);
                        }

                        if (!await _store
                            .MatchAsync(row, assignments, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            Add(source, row, assignments);
                        }
                    }
                    else
                    {
                        throw Invalid("The recurrence contribution declares no clear action.");
                    }
                }
                else if (input.Count != 0)
                {
                    var exceptions = Children(source)
                        .Where(child => child.Kind is GraphSourceKind.Window
                            && child.GraphOwned)
                        .ToArray();

                    if (exceptions.Length != 1)
                    {
                        throw Unsupported("Recurrence withdrawal requires one graph-owned exception destination.");
                    }

                    for (var index = 0; index < input.Count; index++)
                    {
                        var values = await GraphTemporalRows
                            .ChildValuesAsync(_store, exceptions[0], row, cancellationToken)
                            .ConfigureAwait(false);

                        PutWindow(values, exceptions[0], input[index]);
                        Add(exceptions[0], null, values);
                    }
                }
            }
        }
    }

    private async Task DeleteExceptionsAsync(
        GraphRelationalMutationRow rule,
        bool deletingRule,
        CancellationToken cancellationToken
    )
    {
        foreach (var source in Children(rule.Source))
        {
            await foreach (var row in GraphTemporalRows
                .ReadOwnedAsync(_store, source, rule, cancellationToken)

                // WHY: ReadOwnedAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (GraphTemporalWriteValues.ShouldDeleteExceptionOnClear(source.GraphOwned, deletingRule))
                    {
                        Add(source, row, null);
                    }
                }
            }
        }
    }
}
