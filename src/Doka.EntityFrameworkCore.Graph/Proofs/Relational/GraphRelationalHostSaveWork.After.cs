namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalHostSaveWork
{
    async ValueTask IGraphHostAdjacencyPublication.CaptureAfterAsync(
        CancellationToken cancellationToken
    )
    {
        var attempt = _attempt ?? throw Invalid("The verified Host save attempt is absent.");
        await ReadAfterSetsAsync(attempt, cancellationToken)
            .ConfigureAwait(false);

        var verified = 0;

        for (var index = 0; index < _effects.Count; index++)
        {
            if (index == verified)
            {
                verified = await VerifyPageAsync(index, attempt, cancellationToken)
                    .ConfigureAwait(false);
            }

            var effect = _effects[index];
            var store = effect.View.Store;
            var participates = HasDependencyDomain(effect);

            // WHY: Keep ordered index access to capture final values before the next publication step.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < effect.Sources.Count; sourceIndex++)
            {
                var source = effect.Sources[sourceIndex];
                source.After = effect.Entry.State is EntityState.Deleted || source.AfterRead
                    ? source.After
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

    /// <summary>Validates contiguous effects of one protected store and returns the exclusive page end.</summary>
    private async ValueTask<int> VerifyPageAsync(
        int start,
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        const int pageSize = 32;
        var store = _effects[start].View.Store;
        var end = start + 1;

        while (end < _effects.Count
            && end - start < pageSize
            && ReferenceEquals(_effects[end].View.Store, store))
        {
            end++;
        }

        // WHY: Keep the ordinary single-effect path free of batch buffers. For a page, pair every write
        // with its optional before-image in input order so neither aliases nor repeated writes lose attribution.
        List<(GraphRelationalMutationRow Row, IReadOnlyDictionary<IProperty, object?> Claims)>? matches = null;

        for (var index = start; index < end; index++)
        {
            var effect = _effects[index];

            if (effect.Entry.State is EntityState.Deleted)
            {
                effect.Changed = effect.Before is not null;

                continue;
            }

            var actual = effect.After ?? throw Invalid("The admitted Host write produced no physical after-image.");
            var claims = FinalClaims(effect, attempt);

            if (end == start + 1)
            {
                RequireMatch(
                    await store
                        .MatchAsync(actual, claims, cancellationToken)
                        .ConfigureAwait(false));

                effect.Changed = effect.Before is null
                    || !await store
                        .MatchAsync(actual, effect.Before.Values, cancellationToken)
                        .ConfigureAwait(false);

                return end;
            }

            matches ??=
                new List<(GraphRelationalMutationRow Row, IReadOnlyDictionary<IProperty, object?> Claims)>(end - start);

            matches.Add((actual, claims));

            if (effect.Before is { } before)
            {
                matches.Add((actual, before.Values));
            }
        }

        if (matches is null)
        {
            return end;
        }

        var results = await store
            .MatchPageAsync(matches, cancellationToken)
            .ConfigureAwait(false);

        var position = 0;

        for (var index = start; index < end; index++)
        {
            var effect = _effects[index];

            if (effect.Entry.State is not EntityState.Deleted)
            {
                RequireMatch(results[position++]);
                effect.Changed = effect.Before is null || !results[position++];
            }
        }

        return end;
    }

    private static void RequireMatch(
        bool matches
    )
    {
        if (!matches)
        {
            throw Invalid("The native Host after-image differs from its frozen admitted write/output slots.");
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
