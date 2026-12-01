namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphTemporalWritePlan
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task AvailabilityAsync(
        MySqlGraphFeatureSource features,
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken cancellationToken
    )
    {
        var policy = _protection.Descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
        input = GraphWindowSet.Create(input.Windows, policy);

        // WHY: Replace includes the declared recurrence clear action. Equal effective coverage
        // cannot prove that explicit contribution changes are already complete.
        if ((operation is GraphAvailabilityMutationOperation.Extend
                && await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, true, cancellationToken)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Withdraw
                && !await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, false, cancellationToken)
                    .ConfigureAwait(false))
            || (operation is GraphAvailabilityMutationOperation.Replace
                && _protection.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Recurrence
                    && StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path)))
                && await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(owner, input, true, cancellationToken)
                    .ConfigureAwait(false)
                && !await MySqlGraphConfiguredValueValidation
                    .AvailabilityRelationAsync(
                        owner,
                        GraphWindowSet.Unbounded.Except(input),
                        false,
                        cancellationToken)
                    .ConfigureAwait(false)))
        {
            return;
        }

        var start = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityStart);
        var presence = owner.Source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.ValidityPresence);

        if (start is not null)
        {
            var end = owner.Source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd);
            var roles = presence is null
                ? new[] { start, end }
                : [start, end, presence];

            using var values = await features
                .ProjectAsync(owner, roles, cancellationToken)
                .ConfigureAwait(false);

            PlanInlineAvailability(
                owner,
                operation,
                input,
                policy,
                start,
                end,
                presence,
                values);
        }
        else if (presence is null
            || (presence.Flags & GraphRoleFlags.Multiple) == 0)
        {
            throw Unsupported("The owner has no mutable availability declaration.");
        }

        var (sources, windowSources, mutable) = OwnedSources(owner);

        var beforeOwned = GraphWindowSet.Empty;
        var independent = GraphWindowSet.Empty;
        List<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Values)> rows = [];

        try
        {
            foreach (var source in windowSources)
            {
                var sourceRows = await ReadRowsAsync(features, source, owner, cancellationToken)
                    .ConfigureAwait(false);

                var set = SourceWindows(source, sourceRows, rows, policy);

                if (source.GraphOwned)
                {
                    beforeOwned = beforeOwned.Union(set);
                }
                else
                {
                    independent = independent.Union(set);
                }
            }

            RequireIndependentAvailability(independent, input, operation);

            if (start is null)
            {
                var after = GraphTemporalWriteValues.CombineAvailability(
                    beforeOwned,
                    operation is GraphAvailabilityMutationOperation.Extend
                        ? input.Except(independent)
                        : input,
                    operation);

                if (!GraphTemporalWriteValues.SameAvailability(beforeOwned, after))
                {
                    if (mutable.Length != 1)
                    {
                        throw Unsupported("One graph-owned window destination is required for the new coverage.");
                    }

                    RemoveOwnedSections(rows);

                    for (var index = 0; index < after.Count; index++)
                    {
                        var values = await ChildValuesAsync(mutable[0], owner, cancellationToken)
                            .ConfigureAwait(false);

                        PutWindow(values, mutable[0], after[index]);
                        Add(mutable[0], null, values);
                    }
                }
            }
            else if (operation is GraphAvailabilityMutationOperation.Replace)
            {
                RemoveOwnedSections(rows);
            }
            else if (windowSources.Length != 0
                && input.Count != 0)
            {
                throw Unsupported("Single-interval availability cannot independently rewrite additional windows.");
            }

            foreach (var source in sources)
            {
                if (source.Kind is GraphSourceKind.Recurrence
                    && operation is not GraphAvailabilityMutationOperation.Extend)
                {
                    await RecurrencesAsync(features, source, owner, operation, input, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            // WHY: Row buffers are charged when captured, and effects own separate retained snapshots.
            for (var index = 0; index < rows.Count; index++)
            {
                ReleaseRow(rows[index].Values);
            }
        }
    }

    /// <summary>Partitions the sources owned by this page into all, window and graph-owned window sources.</summary>
    private (GraphSourceDescriptor[] Sources, GraphSourceDescriptor[] Windows, GraphSourceDescriptor[] Mutable)
        OwnedSources(
            MySqlGraphWriteProtection.CurrentPage owner
        )
    {
        List<GraphSourceDescriptor> sources = [];
        List<GraphSourceDescriptor> windows = [];
        List<GraphSourceDescriptor> mutable = [];

        foreach (var source in _protection.Descriptor.Sources)
        {
            if (!StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path))
            {
                continue;
            }

            sources.Add(source);

            if (source.Kind is not GraphSourceKind.Window)
            {
                continue;
            }

            windows.Add(source);

            if (source.GraphOwned)
            {
                mutable.Add(source);
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return (sources.ToArray(), windows.ToArray(), mutable.ToArray());
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Decodes one window source's captured rows and retains them for later removal.</summary>
    private static GraphWindowSet SourceWindows(
        GraphSourceDescriptor source,
        List<Dictionary<IProperty, object?>> sourceRows,
        List<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Values)> rows,
        GraphTimePolicy policy
    )
    {
        var startRole = source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityStart);
        var endRole = source.Roles.Single(role => role.Kind is GraphRoleKind.ValidityEnd);
        var all = new GraphTimeWindow[sourceRows.Count];

        for (var rowIndex = 0; rowIndex < sourceRows.Count; rowIndex++)
        {
            var row = sourceRows[rowIndex];
            all[rowIndex] = GraphRelationalFeatureDecoding.DecodeWindow(
                row[startRole.Properties.Single()
                    .Metadata],
                row[endRole.Properties.Single()
                    .Metadata]);

            rows.Add((source, row));
        }

        return GraphWindowSet.Create(all, policy);
    }

    // WHY: Mapped column values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static void PutWindow(
        Dictionary<IProperty, object?> values,
        GraphSourceDescriptor destination,
        GraphTimeWindow window
    )
    {
        Put(
            values,
            destination
                .Roles
                .Single(role => role.Kind is GraphRoleKind.ValidityStart),
            window.Start);

        Put(
            values,
            destination
                .Roles
                .Single(role => role.Kind is GraphRoleKind.ValidityEnd),
            window.End);
    }

    /// <summary>Validates and plans one single-interval representation after its original projection read.</summary>
    private void PlanInlineAvailability(
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        GraphTimePolicy policy,
        GraphRoleDescriptor start,
        GraphRoleDescriptor end,
        GraphRoleDescriptor? presence,
        MySqlGraphRows<object?[]> values
    )
    {
        var before = presence is not null && values[0][2] is false
            ? GraphWindowSet.Empty
            : GraphWindowSet.Create(
                [
                    GraphRelationalFeatureDecoding.DecodeWindow(
                        values[0][0],
                        values[0][1]),
                ],
                policy);

        var after = GraphTemporalWriteValues.CombineAvailability(before, input, operation);

        if (after.Count > 1)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "The single-interval mapping cannot represent disconnected availability.");
        }

        if (after.Count == 0
            && presence is null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.UnrepresentableTemporalResult,
                "An empty single interval requires an explicit mapped presence destination.");
        }

        if (!GraphTemporalWriteValues.SameAvailability(before, after))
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

            Add(owner.Source, Row(owner, 0), assignments);
        }
    }

    /// <summary>Rejects changes that would rewrite an independently owned Host availability contribution.</summary>
    private static void RequireIndependentAvailability(
        GraphWindowSet independent,
        GraphWindowSet input,
        GraphAvailabilityMutationOperation operation
    )
    {
        if ((operation is GraphAvailabilityMutationOperation.Replace
                && independent.Except(input)
                    .Count
                != 0)
            || (operation is GraphAvailabilityMutationOperation.Withdraw
                && independent.Intersect(input)
                    .Count
                != 0))
        {
            throw Invalid("The requested availability change would rewrite an independent Host contribution.");
        }
    }
}
