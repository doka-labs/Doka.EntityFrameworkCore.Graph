namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
    /// <summary>Retains the actual declared feature ranges before the admitted Host persistence step.</summary>
    internal async Task PrepareFeaturesAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();

        // WHY: PrepareFeaturesAsync walks _envelopes in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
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
    private async Task PrepareAffectedFeaturesAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: PrepareAffectedFeaturesAsync walks _plan.Entries in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: PrepareAffectedFeaturesAsync walks entry.AdjacencyBindings in stored order, completing each native
            // operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (!MySqlGraphFeatureSource.HasValues(selected.Source)
                    && !GraphSourceScope.IsAuxiliary(selected.Source.Kind))
                {
                    continue;
                }

                var keys = await DomainsAsync(entry, selected, _bind(selected.Definition), cancellationToken)
                    .ConfigureAwait(false);

                foreach (var key in keys)
                {
                    var envelope = await EnvelopeAsync(_bind(selected.Definition), key, null, cancellationToken)
                        .ConfigureAwait(false);

                    if (entry.State is not EntityState.Added)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                selected.Source,
                                property => entry.Value(selected.Properties[property], original: true),
                                cancellationToken,
                                prepare: true)
                            .ConfigureAwait(false);
                    }

                    if (entry.State is not EntityState.Deleted)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                selected.Source,
                                property => entry.Value(selected.Properties[property], original: false),
                                cancellationToken,
                                prepare: true)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    /// <summary>Checks complete affected owners after actual writes and before proof or effect publication.</summary>
    internal async Task ValidateFeaturesAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        Validate();

        // WHY: ValidateFeaturesAsync walks _plan.Entries in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            // WHY: ValidateFeaturesAsync walks entry.AdjacencyBindings in stored order, completing each native
            // operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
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
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken)
                    .ConfigureAwait(false);

                foreach (var key in keys)
                {
                    var envelope = await EnvelopeAsync(binding, key, null, cancellationToken)
                        .ConfigureAwait(false);

                    if (entry.State is not EntityState.Added)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                source,
                                property => entry.Value(selected.Properties[property], original: true),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (entry.State is not EntityState.Deleted)
                    {
                        await ValidateFeatureInputAsync(
                                envelope.Protection,
                                source,
                                property => entry.FinalValue(selected.Properties[property], attempt),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Composes the owner key of an auxiliary feature row from its mapped values.</summary>
    private static GraphSourceKey FeatureOwnerKey(
        GraphSourceDescriptor source,
        Func<IProperty, object?> value
    )
    {
        var ownerRole = GraphSourceScope.OwnerRole(source);
        var key = ownerRole.KeyBinding ?? throw Invalid("The affected feature has no complete owner binding.");
        var parts = key
            .Components
            .Select(component => component.Property is { } property
                ? value(property.Metadata)
                : component.Literal!.Value)
            .ToArray();

        return GraphSourceKey.FromTracked(key.CanonicalType, MySqlGraphProjection.Compose(key, parts));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task ValidateFeatureInputAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        [InstantHandle(RequireAwait = true)] Func<IProperty, object?> value,
        CancellationToken cancellationToken,
        bool prepare = false
    )
    {
        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge)
        {
            var address = MySqlGraphSourceQuery
                .Locator(source)
                .ToDictionary(property => property, value);

            var row = await protection
                .CaptureHostPointAsync(source, address, before: false, cancellationToken)
                .ConfigureAwait(false);

            if (row is not null)
            {
                if (prepare)
                {
                    await protection
                        .PrepareOwnerFeaturesAsync(row, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await MySqlGraphConfiguredValueValidation
                        .ValidateOriginalAsync(protection, row, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            else if (prepare)
            {
                await protection
                    .PreparePotentialOwnerFeaturesAsync(source, value, cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (!GraphSourceScope.IsAuxiliary(source.Kind))
        {
            return;
        }

        var owner = FeatureOwnerKey(source, value);
        using var borrowed = protection.BorrowVersionScope();
        using var current = await protection
            .OpenFeatureParentsAsync(borrowed, source, owner, cancellationToken)
            .ConfigureAwait(false);

        if (current is null)
        {
            return;
        }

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
                var ordinal = index;
                await ValidateFeatureInputAsync(
                        protection,
                        page.Source,
                        property => page.Root.Value(page[ordinal], property),
                        cancellationToken,
                        prepare)
                    .ConfigureAwait(false);
            }
        }
    }
}
