namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphTemporalWritePlan
{
    private async ValueTask<List<Dictionary<IProperty, object?>>> ReadRowsAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.CurrentPage owner,
        CancellationToken cancellationToken
    )
    {
        List<Dictionary<IProperty, object?>> result = [];
        using var current = await features
            .OpenOwnedAsync(source, owner, 0, cancellationToken, FeatureProperties(source))
            .ConfigureAwait(false);

        try
        {
            while (true)
            {
                using var page = await current
                    .ReadAsync(64, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    return result;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    var values = Row(page, index);
                    _protection.Frame.Execution.Retain(checked(values.Count + 1));
                    result.Add(values);
                }
            }
        }
        catch
        {
            // WHY: Release already decoded temporal rows in their retained order when reading another row fails.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < result.Count; index++)
            {
                ReleaseRow(result[index]);
            }

            throw;
        }
    }

    private void ReleaseRow(
        Dictionary<IProperty, object?> values
    )
    {
        _protection.Frame.Execution.Release(checked(values.Count + 1));
        values.Clear();
    }

    private async ValueTask<Dictionary<IProperty, object?>> ChildValuesAsync(
        GraphSourceDescriptor child,
        MySqlGraphWriteProtection.CurrentPage parent,
        CancellationToken cancellationToken,
        int ordinal = 0
    )
    {
        var role = GraphSourceScope.OwnerRole(child);
        var key = role.KeyBinding ?? throw Invalid("The child has no complete declared owner key.");
        GraphSourceKey owner;

        if (parent.Source.Kind is GraphSourceKind.Recurrence)
        {
            var ruleKey = parent.Source.Roles.Single(candidate => candidate.Kind is GraphRoleKind.RecurrenceRuleKey)
                    .KeyBinding
                ?? throw Invalid("The recurrence has no complete rule identity.");

            owner = GraphSourceKey.FromTracked(
                ruleKey.CanonicalType,
                MySqlGraphProjection.Compose(ruleKey, parent.Root.Components(ruleKey, parent[ordinal])));
        }
        else if (parent.Source.Kind is GraphSourceKind.Edge
            && !_protection.Descriptor.IsMultigraph)
        {
            using var endpoints = await _protection
                .ReadOriginalEndpointsAsync(parent, parent[ordinal], cancellationToken)
                .ConfigureAwait(false);

            var from = MySqlGraphProjection.Compose(
                endpoints.From.Source.Key!,
                endpoints.From.Root.Components(endpoints.From.Source.Key!, endpoints.From.Values));

            var to = MySqlGraphProjection.Compose(
                endpoints.To.Source.Key!,
                endpoints.To.Root.Components(endpoints.To.Source.Key!, endpoints.To.Values));

            owner = GraphRelationalCanonicalIdentity.CreateSimpleKey(key.CanonicalType, from, to, endpoints.Kind);
        }
        else
        {
            var identity = parent.Source.Key ?? throw Invalid("The child parent has no canonical key.");
            owner = GraphSourceKey.FromTracked(
                identity.CanonicalType,
                MySqlGraphProjection.Compose(identity, parent.Root.Components(identity, parent[ordinal])));
        }

        var result = new Dictionary<IProperty, object?>();
        AddKey(key, owner, result);

        if (child.GraphKey is { } graph)
        {
            AddKey(graph, _protection.GraphKey, result);
        }

        if (child.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            result[discriminator] = child.Metadata.GetDiscriminatorValue();
        }

        return result;
    }

    private static void AddKey(
        GraphKeyDescriptor key,
        GraphKeyValue value,
        Dictionary<IProperty, object?> result
    )
    {
        var parts = value.Split(key);

        for (var index = 0; index < key.Components.Count; index++)
        {
            if (key.Components[index].Property is { } property)
            {
                result[property.Metadata] = MySqlGraphProjection.Snapshot(property.Metadata, parts[index]);
            }
        }
    }

    private static IProperty[] FeatureProperties(
        GraphSourceDescriptor source
    ) => MySqlGraphWriteProtection
        .MaintenanceScope
        .RequiredProperties(source)
        .Concat(MySqlGraphSourceQuery.Locator(source))
        .Concat(
            source
                .Roles
                .SelectMany(role => role.Properties)
                .Select(property => property.Metadata))
        .Distinct()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Dictionary<IProperty, object?> Row(
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal
    ) => FeatureProperties(page.Source)
        .ToDictionary(
            property => property,
            property => MySqlGraphProjection.Snapshot(
                property,
                page.Root.Value(page[ordinal], property)));
}
