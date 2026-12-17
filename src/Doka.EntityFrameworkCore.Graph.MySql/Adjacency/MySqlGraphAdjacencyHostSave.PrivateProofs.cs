namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: MySQL keeps the foreign key from a private proof to its owner restrictive, because a cascade would bypass the
// triggers of the change journal. A Host save therefore retires the proofs of every node and edge that it deletes
// before EF Core deletes it, and initializes the proofs of every node and edge that it inserts after the save, as the
// writers of Graph do. The portable providers reach the same state through their cascade and FinishOwnerAsync. A new
// instance stays uninitialized until its explicit rebuild, as its adjacency does.
internal sealed partial class MySqlGraphAdjacencyHostSave
{
    private async Task RetirePrivateOwnersAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: Retire in entry order; each retirement completes its native statements before the next one starts.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            if (entry.State is not EntityState.Deleted)
            {
                continue;
            }

            foreach (var selected in PrivateOwners(entry))
            {
                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken)
                    .ConfigureAwait(false);

                foreach (var key in keys)
                {
                    var envelope = await EnvelopeAsync(binding, key, _guard, cancellationToken)
                        .ConfigureAwait(false);

                    var owner = await envelope
                        .Protection
                        .CaptureHostPointAsync(
                            selected.Source,
                            ReadAddress(entry, selected, null, original: true),
                            before: true,
                            cancellationToken)
                        .ConfigureAwait(false);

                    // WHY: An owner that is already absent has no proof left; EF Core then reports the missing row.
                    if (owner is not null)
                    {
                        await MySqlGraphVersions
                            .RetireHostOwnerAsync(envelope.Protection, owner, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private async Task InitializePrivateOwnersAsync(
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        // WHY: Initialize in entry order; each initialization completes its native statements before the next one.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var entryIndex = 0; entryIndex < _plan.Entries.Count; entryIndex++)
        {
            var entry = _plan.Entries[entryIndex];

            if (entry.State is not EntityState.Added)
            {
                continue;
            }

            foreach (var selected in PrivateOwners(entry))
            {
                var binding = _bind(selected.Definition);
                var keys = await DomainsAsync(entry, selected, binding, cancellationToken, attempt)
                    .ConfigureAwait(false);

                foreach (var key in keys)
                {
                    var envelope = await EnvelopeAsync(binding, key, _guard, cancellationToken)
                        .ConfigureAwait(false);

                    var owner = await envelope
                            .Protection
                            .CaptureHostPointAsync(
                                selected.Source,
                                ReadAddress(entry, selected, attempt, original: false),
                                before: false,
                                cancellationToken)
                            .ConfigureAwait(false)
                        ?? throw Invalid("An inserted owner of a private proof is absent after the Host save.");

                    await MySqlGraphVersions
                        .InitializeHostOwnerAsync(envelope.Protection, owner, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Selects each node and edge source of an entry once if it carries private proofs.</summary>
    private static IEnumerable<GraphHostAdjacencyBinding> PrivateOwners(
        GraphHostMutationPlan.EntrySnapshot entry
    )
    {
        HashSet<GraphSourceDescriptor>? seen = null;

        // WHY: Keep the binding order of the entry; an alias of the same source must not retire it twice.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entry.AdjacencyBindings.Count; index++)
        {
            var selected = entry.AdjacencyBindings[index];

            if (selected.Source is
                {
                    PrivateProofs: not null,
                    Kind: GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge,
                }
                && (seen ??= new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance)).Add(
                    selected.Source))
            {
                yield return selected;
            }
        }
    }
}
