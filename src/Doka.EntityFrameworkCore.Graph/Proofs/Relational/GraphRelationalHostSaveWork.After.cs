namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    async ValueTask IGraphHostAdjacencyPublication.CaptureAfterAsync(
        CancellationToken cancellationToken
    )
    {
        var attempt = _attempt ?? throw Invalid("The verified Host save attempt is absent.");

        // WHY: Keep ordered index access to capture final values before the next publication step.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            var effect = _effects[index];
            var store = effect.View.Store;
            var locator = Locator(effect.Entry, original: false, attempt);
            effect.After = effect.Entry.State is EntityState.Deleted
                ? null
                : await store
                    .ReadPhysicalRowAsync(
                        effect.Entry.EntityType,
                        locator,
                        cancellationToken,
                        effect.Entry.Properties)
                    .ConfigureAwait(false);

            if (effect.Entry.State is EntityState.Deleted)
            {
                using var remaining = await store
                    .ReadPhysicalRowAsync(
                        effect.Entry.EntityType,
                        Locator(effect.Entry, original: true, null),
                        cancellationToken,
                        effect.Entry.Properties)
                    .ConfigureAwait(false);

                if (remaining is not null)
                {
                    throw Invalid("The selected Host deletion left its actual physical owner present.");
                }
            }
            else
            {
                var actual = effect.After ?? throw Invalid("The admitted Host write produced no physical after-image.");
                if (!await store
                    .MatchAsync(actual, FinalClaims(effect, attempt), cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The native Host after-image differs from its frozen admitted write/output slots.");
                }
            }

            effect.Changed = effect.Before is null
                ? effect.After is not null
                : effect.After is null
                || !await store
                    .MatchAsync(effect.After, effect.Before.Values, cancellationToken)
                    .ConfigureAwait(false);

            var participates = HasDependencyDomain(effect);

            // WHY: Keep ordered index access to capture final values before the next publication step.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];
                source.After = effect.Entry.State is EntityState.Deleted
                    ? null
                    : await LogicalAsync(
                            store,
                            source.Source,
                            SourceLocator(
                                effect.Entry,
                                source.Source,
                                source.Aliases,
                                original: false,
                                attempt),
                            cancellationToken)
                        .ConfigureAwait(false);

                participates |= source.Before is not null || source.After is not null;

                if (effect.Changed
                    && GraphSourceScope.IsAuxiliary(source.Source.Kind))
                {
                    MarkAuxiliaryParentsChanged(source);
                }
            }

            // WHY: An aliased Host table can contain rows excluded from every graph source.
            // Physical persistence alone cannot advance that graph's optimistic revision.
            effect.View.Changed |= effect.Changed && participates;
        }

        // WHY: Keep ordered index access to capture final values before the next publication step.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            await IndexTrackedOriginalsAsync(_views[index], after: true, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    async ValueTask IGraphHostAdjacencyPublication.PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to finish each retained effect before advancing publication.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _effects.Count; index++)
        {
            await FinishSourcesAsync(_effects[index], phase, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to finish each retained effect before advancing publication.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            await FinishNonlocalSourcesAsync(_views[index], (int)phase, cancellationToken)
                .ConfigureAwait(false);

            if (phase is GraphHostAdjacencyPublicationPhase.Original)
            {
                await FinishIncidentSourcesAsync(_views[index], cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    async ValueTask IGraphHostAdjacencyPublication.CompleteAfterAsync(
        CancellationToken cancellationToken
    )
    {
        await FinishAuxiliaryParentsAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Keep ordered index access to finish retained views before releasing their suspension.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _views.Count; index++)
        {
            var view = _views[index];

            if (view.Suspension is { } suspension)
            {
                await suspension
                    .CompleteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (view.Changed)
            {
                await view
                    .Store
                    .RecordInstanceChangedAsync(cancellationToken)
                    .ConfigureAwait(false);

                _executor.Changed();
            }
        }
    }

    private static void MarkAuxiliaryParentsChanged(
        SourceEffect source
    )
    {
        // WHY: Keep ordered index access to capture final values before the next publication step.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parent = 0; parent < source.AuxiliaryParents.Count; parent++)
        {
            source.AuxiliaryParents[parent].Changed = true;
        }
    }

    private static Dictionary<IProperty, object?> FinalClaims(
        Effect effect,
        GraphHostProofSaveAttempt attempt
    )
    {
        var claims = new Dictionary<IProperty, object?>();

        // WHY: Capture selected final values by index in the admitted property order before matching the owner
        // row.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var property = 0; property < effect.Entry.Properties.Count; property++)
        {
            var selected = effect.Entry.Properties[property];

            if (effect.Entry.IsWritten(selected)
                && (!effect.Entry.IsUnknown(selected)
                    || attempt.Plan.Outputs.Any(slot => ReferenceEquals(slot.Entry, effect.Entry.Entry)
                        && ReferenceEquals(slot.Selection.Metadata, selected))))
            {
                claims.Add(selected, effect.Entry.FinalValue(selected, attempt));
            }
        }

        return claims;
    }
}
