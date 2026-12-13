namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
    private (string Source, string Target)[]? _verifiedRemoval;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    async ValueTask IGraphHostAdjacencyPublication.PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    )
    {
        // WHY: Publication shares one stored-identity and cleanup owner across all original sources;
        // per-source async wrappers would add suspension state without changing the publication rule.
        var attempt = _attempt ?? throw Invalid("The verified Host persistence attempt is absent.");

        if (phase is GraphHostAdjacencyPublicationPhase.Instance)
        {
            await VerifyNewInstancesAsync(attempt, cancellationToken)
                .ConfigureAwait(false);

            // WHY: PublishAfterAsync walks _envelopes in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _envelopes.Count; index++)
            {
                var envelope = _envelopes[index];

                if (envelope.VerifyInstance
                    && !await _scope
                        .TryVerifyEndingInstanceAsync(envelope.Protection, cancellationToken)
                        .ConfigureAwait(false))
                {
                    await envelope
                        .Protection
                        .RequireHostInstanceAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return;
        }

        if (phase is GraphHostAdjacencyPublicationPhase.Node)
        {
            await PublishNodeBirthsAsync(attempt, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (phase is not GraphHostAdjacencyPublicationPhase.Original)
        {
            return;
        }

        if (_verifiedRemoval is { } removal)
        {
            await PublishPairsAsync(removal, GraphDirectEdgeChangeKind.Removed, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        if (_verifiedAdditions is { } additions)
        {
            var batch = _verifiedBatch ?? throw Invalid("The Host additions lost their verified owner.");
            await batch
                .PublishAdjacencyAsync(_plan, attempt, cancellationToken)
                .ConfigureAwait(false);

            await PublishPairsAsync(additions, GraphDirectEdgeChangeKind.Added, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        var guard = _guard;
        var stored = new HashSet<RowIdentity>();

        // WHY: PublishAfterAsync walks _envelopes in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var envelopeIndex = 0; envelopeIndex < _envelopes.Count; envelopeIndex++)
        {
            var envelope = _envelopes[envelopeIndex];

            foreach (var source in envelope.DependentSources)
            {
                var addresses = await envelope
                    .Protection
                    .CaptureHostDomainAddressesAsync(source, cancellationToken)
                    .ConfigureAwait(false);

                for (var addressIndex = 0; addressIndex < addresses.Count; addressIndex++)
                {
                    await PutCurrentAsync(
                            envelope,
                            source,
                            addresses[addressIndex].Address,
                            stored,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        // WHY: Incident originals may not themselves be tracked Host writes. Re-read their
        // protected actual physical addresses, rather than fabricate entries for them.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _originals.Count; index++)
        {
            var original = _originals[index];
            await PutCurrentAsync(
                    original.Envelope,
                    original.Row.Source,
                    original.Address,
                    stored,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: PublishAfterAsync walks _plan.Entries in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            if (entry.State is EntityState.Deleted)
            {
                continue;
            }

            // WHY: PublishAfterAsync walks entry.AdjacencyBindings in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                if (selected.Source.Kind is not GraphSourceKind.Edge)
                {
                    continue;
                }

                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken, attempt)
                    .ConfigureAwait(false);

                foreach (var key in keys)
                {
                    var envelope = await EnvelopeAsync(binding, key, guard, cancellationToken)
                        .ConfigureAwait(false);

                    await PutCurrentAsync(
                            envelope,
                            selected.Source,
                            ReadAddress(entry, selected, attempt, original: false),
                            stored,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        if (_captureDirect)
        {
            // WHY: PublishAfterAsync walks _originals in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _originals.Count; index++)
            {
                var original = _originals[index];

                if (!stored.Contains(RowIdentity.Create(original.Envelope, original.Row.Source, original.Row)))
                {
                    var before = original.Envelope.DirectBefore?.GetValueOrDefault(
                        RowIdentity.Create(original.Envelope, original.Row.Source, original.Row));

                    if (before is not null)
                    {
                        await MySqlGraphEdgeWriter
                            .PublishHostChangeAsync(
                                original.Envelope.Protection,
                                before,
                                null,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        var completedRecords = stored.Count;
        stored.Clear();
        Release(completedRecords);
    }

    private Task PublishPairsAsync(
        (string Source, string Target)[] pairs,
        GraphDirectEdgeChangeKind kind,
        CancellationToken cancellationToken
    )
    {
        var publisher = MySqlGraphMutationGroup.Find(_scope.Binding)
                ?.HostPublisher
            ?? throw Invalid("The verified Host pairs lost their typed direct publisher.");

        return publisher.PublishHostPairsAsync(_envelopes[0].Protection, pairs, kind, cancellationToken);
    }
}
