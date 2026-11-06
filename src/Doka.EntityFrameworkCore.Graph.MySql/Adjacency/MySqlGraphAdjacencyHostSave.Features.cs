namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
    /// <summary>Retains the actual declared feature ranges before the admitted Host persistence step.</summary>
    internal async ValueTask PrepareFeaturesAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();

        for (var index = 0; index < _envelopes.Count; index++)
        {
            await _envelopes[index]
                .Protection
                .PrepareFeaturesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await PrepareAffectedFeaturesAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Captures affected owners from the same frozen preflight entries before Host writes.</summary>
    private async ValueTask PrepareAffectedFeaturesAsync(
        CancellationToken token
    )
    {
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (!MySqlGraphFeatureSource.HasValues(selected.Source)
                    && !GraphSourceScope.IsAuxiliary(selected.Source.Kind))
                {
                    continue;
                }

                var keys = await DomainsAsync(entry, selected, _bind(selected.Definition), token)
                    .ConfigureAwait(false);

                for (var index = 0; index < keys.Count; index++)
                {
                    var envelope = await EnvelopeAsync(_bind(selected.Definition), keys[index], null, token)
                        .ConfigureAwait(false);

                    if (entry.State is not EntityState.Added)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                selected.Source,
                                property => entry.Value(selected.Properties[property], original: true),
                                token,
                                prepare: true)
                            .ConfigureAwait(false);
                    }

                    if (entry.State is not EntityState.Deleted)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                selected.Source,
                                property => entry.Value(selected.Properties[property], original: false),
                                token,
                                prepare: true)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <summary>Checks complete affected owners after actual writes and before proof or effect publication.</summary>
    internal async ValueTask ValidateFeaturesAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken token
    )
    {
        Validate();

        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];
                var source = selected.Source;

                if (!MySqlGraphFeatureSource.HasValues(source)
                    && !GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, token)
                    .ConfigureAwait(false);

                for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
                {
                    var envelope = await EnvelopeAsync(binding, keys[keyIndex], null, token)
                        .ConfigureAwait(false);

                    if (entry.State is not EntityState.Added)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                source,
                                property => entry.Value(selected.Properties[property], original: true),
                                token)
                            .ConfigureAwait(false);
                    }

                    if (entry.State is not EntityState.Deleted)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                source,
                                property => entry.FinalValue(selected.Properties[property], attempt),
                                token)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private static async ValueTask ValidateFeatureInputAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        Func<IProperty, object?> value,
        CancellationToken token,
        bool prepare = false
    )
    {
        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
        {
            var address = MySqlGraphSourceQuery
                .Locator(source)
                .ToDictionary(property => property, value);

            var row = await protection
                .CaptureHostPointAsync(source, address, before: false, token)
                .ConfigureAwait(false);

            if (row is not null)
            {
                if (prepare)
                {
                    await protection
                        .PrepareOwnerFeaturesAsync(row, token)
                        .ConfigureAwait(false);
                }
                else
                {
                    await MySqlGraphConfiguredValueValidation
                        .ValidateOriginalAsync(protection, row, token)
                        .ConfigureAwait(false);
                }
            }
            else if (prepare)
            {
                await protection
                    .PreparePotentialOwnerFeaturesAsync(source, value, token)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (!GraphSourceScope.IsAuxiliary(source.Kind))
        {
            return;
        }

        var ownerRole = GraphSourceScope.OwnerRole(source);
        var key = ownerRole.KeyBinding ?? throw Invalid("The affected feature has no complete owner binding.");
        var parts = key
            .Components
            .Select(component => component.Property is { } property
                ? value(property.Metadata)
                : component.Literal!.Value)
            .ToArray();

        var owner = MySqlGraphProjection.Compose(key, parts);
        using var borrowed = protection.BorrowVersionScope();
        using var current = await protection
            .OpenFeatureParentsAsync(borrowed, source, owner, token)
            .ConfigureAwait(false);

        if (current is null)
        {
            return;
        }

        while (true)
        {
            using var page = await current
                .ReadAsync(64, token)
                .ConfigureAwait(false);

            if (page is null)
            {
                return;
            }

            for (var index = 0; index < page.Count; index++)
            {
                var ordinal = index;
                await ValidateFeatureInputAsync(
                        protection,
                        page.Source,
                        property => page.Root.Value(page[ordinal], property),
                        token,
                        prepare)
                    .ConfigureAwait(false);
            }
        }
    }
}
