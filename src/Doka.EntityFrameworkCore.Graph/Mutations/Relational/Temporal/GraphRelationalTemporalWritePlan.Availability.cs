namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalTemporalWritePlan
{
    private async ValueTask AvailabilityAsync(
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken token
    )
    {
        input = GraphWindowSet.Create(input.Windows, Policy);
        using var effective = await GraphRelationalConfiguredValues
            .ReadAsync(_store, _owner, token)
            .ConfigureAwait(false);

        // WHY: Replace includes the declared recurrence clear action. Equal effective coverage
        // cannot prove that explicit contribution changes are already complete.
        if ((operation is GraphAvailabilityMutationOperation.Extend
                && await effective
                    .RelatesAsync(input, true, token)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Withdraw
                && !await effective
                    .RelatesAsync(input, false, token)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Replace
                && !Children(_owner.Source)
                    .Any(source => source.Kind is GraphSourceKind.Recurrence)
                && await effective
                    .RelatesAsync(input, true, token)
                    .ConfigureAwait(false)
                && !await effective
                    .RelatesAsync(GraphWindowSet.Unbounded.Except(input), false, token)
                    .ConfigureAwait(false)))
        {
            return;
        }

        var start = _owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var presence = _owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityPresence);

        if (start is not null)
        {
            var end = _owner.Source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd);
            var roles = presence is null
                ? new[] { start, end }
                : [start, end, presence];

            using var values = await GraphTemporalRoleValues
                .ReadAsync(_store, _owner, roles, token)
                .ConfigureAwait(false);

            var before = presence is not null && values.Values[2] is false
                ? GraphWindowSet.Empty
                : GraphWindowSet.Create(
                    [
                        GraphRelationalFeatureDecoding.DecodeWindow(
                            values.Values[0],
                            values.Values[1]),
                    ],
                    Policy);

            var after = Combine(before, input, operation);

            if (after.Count > 1
                || (after.Count == 0 && presence is null))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.UnrepresentableTemporalResult,
                    "The single-interval mapping cannot represent the requested disconnected or absent coverage.");
            }

            if (!Same(before, after))
            {
                var assignments = new Dictionary<IProperty, object?>();
                Put(
                    assignments,
                    start,
                    after.Count == 0
                        ? null
                        : after[0].Start);

                Put(
                    assignments,
                    end,
                    after.Count == 0
                        ? null
                        : after[0].End);

                if (presence is not null)
                {
                    Put(assignments, presence, after.Count != 0);
                }

                Add(_owner.Source, _owner, assignments);
            }
        }
        else if (presence is null
            || (presence.Flags & GraphRoleFlags.Multiple) == 0)
        {
            throw Unsupported("The actual owner has no mutable availability declaration.");
        }

        var windows = Children(_owner.Source)
            .Where(source => source.Kind is GraphSourceKind.Window)
            .ToArray();

        var writable = windows
            .Where(source => source.GraphOwned)
            .ToArray();

        using var owned = new GraphRetainedValueBuffer<GraphTimeWindow>(_store.Execution, 4);
        using var independent = new GraphRetainedValueBuffer<GraphTimeWindow>(_store.Execution, 4);
        var captured = new List<GraphRelationalMutationRow>();

        try
        {
            for (var sourceIndex = 0; sourceIndex < windows.Length; sourceIndex++)
            {
                var source = windows[sourceIndex];
                var roles = source
                    .Roles
                    .Where(role => role.Kind is GraphRoleKind.ValidityStart
                        or GraphRoleKind.ValidityEnd)
                    .ToArray();

                await foreach (var row in GraphTemporalRows
                    .ReadOwnedAsync(_store, source, _owner, token)
                    .ConfigureAwait(false))
                {
                    Capture(captured, row);
                    using var values = await GraphTemporalRoleValues
                        .ReadAsync(_store, row, roles, token)
                        .ConfigureAwait(false);

                    var window = GraphRelationalFeatureDecoding.DecodeWindow(
                        values.Values[GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityStart)],
                        values.Values[GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityEnd)]);

                    (source.GraphOwned
                        ? owned
                        : independent).Add(window);
                }
            }

            var beforeOwned = GraphWindowSet.Create(owned.Span, Policy);
            var host = GraphWindowSet.Create(independent.Span, Policy);

            if ((operation is GraphAvailabilityMutationOperation.Replace
                    && host.Except(input)
                        .Count
                    != 0)
                || (operation is GraphAvailabilityMutationOperation.Withdraw
                    && host.Intersect(input)
                        .Count
                    != 0))
            {
                throw Invalid("The requested availability change would rewrite an independent Host contribution.");
            }

            if (start is null)
            {
                var after = Combine(
                    beforeOwned,
                    operation is GraphAvailabilityMutationOperation.Extend
                        ? input.Except(host)
                        : input,
                    operation);

                if (!Same(beforeOwned, after))
                {
                    if (writable.Length != 1)
                    {
                        throw Unsupported("One graph-owned window destination is required for the new coverage.");
                    }

                    for (var index = 0; index < captured.Count; index++)
                    {
                        if (captured[index].Source.GraphOwned)
                        {
                            Add(captured[index].Source, captured[index], null);
                        }
                    }

                    for (var index = 0; index < after.Count; index++)
                    {
                        var values = await GraphTemporalRows
                            .ChildValuesAsync(_store, writable[0], _owner, token)
                            .ConfigureAwait(false);

                        PutWindow(values, writable[0], after[index]);
                        Add(writable[0], null, values);
                    }
                }
            }
            else if (operation is GraphAvailabilityMutationOperation.Replace)
            {
                for (var index = 0; index < captured.Count; index++)
                {
                    if (captured[index].Source.GraphOwned)
                    {
                        Add(captured[index].Source, captured[index], null);
                    }
                }
            }
            else if (windows.Length != 0
                && input.Count != 0)
            {
                throw Unsupported("Single-interval availability cannot independently rewrite additional windows.");
            }

            foreach (var source in Children(_owner.Source)
                .Where(source => source.Kind is GraphSourceKind.Recurrence))
            {
                if (operation is not GraphAvailabilityMutationOperation.Extend)
                {
                    await RecurrencesAsync(source, operation, input, token)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Release(captured);
        }
    }

    private async ValueTask RecurrencesAsync(
        GraphSourceDescriptor source,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken token
    )
    {
        await foreach (var row in GraphTemporalRows
            .ReadOwnedAsync(_store, source, _owner, token)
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
                        await DeleteExceptionsAsync(row, true, token)
                            .ConfigureAwait(false);

                        Add(source, row, null);
                    }
                    else if (clear.Length != 0)
                    {
                        await DeleteExceptionsAsync(row, false, token)
                            .ConfigureAwait(false);

                        var assignments = new Dictionary<IProperty, object?>();

                        for (var index = 0; index < clear.Length; index++)
                        {
                            Put(assignments, clear[index], clear[index].Constant!.Value);
                        }

                        if (!await _store
                            .MatchAsync(row, assignments, token)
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
                            .ChildValuesAsync(_store, exceptions[0], row, token)
                            .ConfigureAwait(false);

                        PutWindow(values, exceptions[0], input[index]);
                        Add(exceptions[0], null, values);
                    }
                }
            }
        }
    }

    private async ValueTask DeleteExceptionsAsync(
        GraphRelationalMutationRow rule,
        bool deletingRule,
        CancellationToken token
    )
    {
        foreach (var source in Children(rule.Source))
        {
            await foreach (var row in GraphTemporalRows
                .ReadOwnedAsync(_store, source, rule, token)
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

    private void Capture(
        List<GraphRelationalMutationRow> rows,
        GraphRelationalMutationRow row
    )
    {
        var retained = false;

        try
        {
            _store.Execution.Retain(1);
            retained = true;
            rows.Add(row);
        }
        catch
        {
            row.Dispose();

            if (retained)
            {
                _store.Execution.Release(1);
            }

            throw;
        }
    }

    private void Release(
        List<GraphRelationalMutationRow> rows
    )
    {
        for (var index = 0; index < rows.Count; index++)
        {
            rows[index]
                .Dispose();
        }

        _store.Execution.Release(rows.Count);
        rows.Clear();
    }

    private static void PutWindow(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor source,
        GraphTimeWindow window
    )
    {
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityStart), window.Start);
        Put(values, source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd), window.End);
    }
}
