namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphTemporalWritePlan
{
    private async Task RecurrencesAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage owner,
        GraphAvailabilityMutationOperation operation,
        GraphWindowSet input,
        CancellationToken cancellationToken
    )
    {
        using var current = await features
            .OpenOwnedAsync(source, owner, 0, cancellationToken, FeatureProperties(source))
            .ConfigureAwait(false);

        while (true)
        {
            using var page = await current
                .ReadAsync(64, cancellationToken)
                .ConfigureAwait(false);

            if (page is null)
            {
                return;
            }

            for (var index = 0; index < page.Count; index++)
            {
                var row = Row(page, index);

                if (operation is GraphAvailabilityMutationOperation.Replace)
                {
                    var clear = ClearRoles(source);

                    if (clear.Any(role => (role.Flags & GraphRoleFlags.DeleteOnClear) != 0))
                    {
                        await DeleteExceptionsAsync(features, source, page, index, true, cancellationToken)
                            .ConfigureAwait(false);

                        Add(source, row, null);
                    }
                    else if (clear.Length != 0)
                    {
                        await DeleteExceptionsAsync(features, source, page, index, false, cancellationToken)
                            .ConfigureAwait(false);

                        var values = ClearValues(clear);
                        using var claims = Claims(values);
                        var stored = await _protection
                            .CaptureFeaturePageRowAsync(page, index, cancellationToken)
                            .ConfigureAwait(false);

                        if (!await claims
                            .MatchesAsync(_protection, stored, cancellationToken)
                            .ConfigureAwait(false))
                        {
                            Add(source, row, values);
                        }
                    }
                    else
                    {
                        throw Invalid("The recurrence contribution declares no clear action.");
                    }
                }
                else if (input.Count != 0)
                {
                    var exception = ExceptionDestination(source);

                    for (var cutIndex = 0; cutIndex < input.Count; cutIndex++)
                    {
                        var values = await ChildValuesAsync(exception, page, cancellationToken, index)
                            .ConfigureAwait(false);

                        PutWindow(values, exception, input[cutIndex]);
                        Add(exception, null, values);
                    }
                }
            }
        }
    }

    private static GraphRoleDescriptor[] ClearRoles(
        GraphSourceDescriptor source
    )
    {
        List<GraphRoleDescriptor> clear = [];

        foreach (var role in source.Roles)
        {
            if (role.Kind is GraphRoleKind.RecurrenceClear)
            {
                clear.Add(role);
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return clear.ToArray();
    }

    // WHY: Clear constants carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static Dictionary<IProperty, object?> ClearValues(
        GraphRoleDescriptor[] clear
    )
    {
        var values = new Dictionary<IProperty, object?>();

        foreach (var component in clear)
        {
            Put(values, component, component.Constant!.Value);
        }

        return values;
    }

    /// <summary>Selects the one graph-owned exception window destination of a recurrence source.</summary>
    private GraphSourceDescriptor ExceptionDestination(
        GraphSourceDescriptor source
    )
    {
        GraphSourceDescriptor? destination = null;
        var count = 0;

        foreach (var child in _protection.Descriptor.Sources)
        {
            if (child.Kind is GraphSourceKind.Window
                && StringComparer.Ordinal.Equals(child.OwnerPath, source.Path)
                && child.GraphOwned)
            {
                destination = child;
                count++;
            }
        }

        return count == 1
            ? destination!
            : throw Unsupported("Recurrence withdrawal requires one graph-owned exception destination.");
    }

    private async Task DeleteExceptionsAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage parent,
        int ordinal,
        bool deletingRule,
        CancellationToken cancellationToken
    )
    {
        var children = _protection
            .Descriptor
            .Sources
            .Where(child =>
                StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
            .ToArray();

        foreach (var child in children)
        {
            using var current = await features
                .OpenOwnedAsync(
                    child,
                    parent,
                    ordinal,
                    cancellationToken,
                    FeatureProperties(child))
                .ConfigureAwait(false);

            while (true)
            {
                using var page = await current
                    .ReadAsync(64, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    if (GraphTemporalWriteValues.ShouldDeleteExceptionOnClear(
                        child.GraphOwned,
                        deletingRule))
                    {
                        Add(child, Row(page, index), null);
                    }
                }
            }
        }
    }
}
