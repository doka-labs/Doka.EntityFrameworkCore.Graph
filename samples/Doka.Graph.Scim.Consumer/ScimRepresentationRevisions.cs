namespace Doka.Graph.Scim.Consumer;

/// <summary>Turns the effects of one membership change into representation revisions and journal entries.</summary>
/// <remarks>Both ways of changing a membership use this step, so they produce the same SCIM results.</remarks>
internal static class ScimRepresentationRevisions
{
    /// <summary>Requests the exact delta from non-Group subjects to the Groups that contain them.</summary>
    /// <param name="writer">The mutation writer of the directory.</param>
    /// <returns>The delta request of a membership change.</returns>
    internal static GraphReachabilityDeltaRequest<Guid, ScimResourceKey> Request(
        GraphMutationWriter<Guid, ScimResourceKey, SimpleEdgeKey<ScimResourceKey>> writer
    ) => writer
        .ReachabilityDelta()
        .Structural()
        .Sources(node => node.Key.Kind != ScimResourceKinds.Group)
        .Targets(node => node.Key.Kind == ScimResourceKinds.Group);

    /// <summary>Tracks a new revision and a journal entry for every resource whose representation changed.</summary>
    /// <param name="context">The Host context that saves the staged rows.</param>
    /// <param name="directory">The isolated directory.</param>
    /// <param name="operationId">The Host correlation for journal consumers.</param>
    /// <param name="effects">The borrowed effects of the change.</param>
    /// <param name="cancellationToken">The caller's cancellation signal.</param>
    /// <returns>Completion after the affected rows are tracked.</returns>
    internal static async Task StageAsync(
        ScimGraphContext context,
        Guid directory,
        Guid operationId,
        GraphMutationEffects<Guid, ScimResourceKey, SimpleEdgeKey<ScimResourceKey>> effects,
        CancellationToken cancellationToken
    )
    {
        // WHY: The declared nopad binary ID collation has the same equality as these opaque keys.
        var affected = new HashSet<ScimResourceKey>();
        await CollectSubjectsAsync(effects.Reachability!.Added, affected, cancellationToken)
            .ConfigureAwait(false);

        await CollectSubjectsAsync(effects.Reachability.Removed, affected, cancellationToken)
            .ConfigureAwait(false);

        await foreach (var batch in effects.DirectEdges!
            .ReadBatchesAsync(256, cancellationToken)

            // WHY: ReadBatchesAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            // WHY: Consume the current indexed change batch before advancing its owning stream.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < batch.Count; index++)
            {
                var change = batch[index];
                affected.Add(change.Edge.Target);

                if (change.Edge.Source.Kind != ScimResourceKinds.Group)
                {
                    // WHY: Directness can change the representation while reachability stays unchanged.
                    affected.Add(change.Edge.Source);
                }
            }
        }

        await StageRevisionsAsync(context, directory, operationId, affected, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task StageRevisionsAsync(
        ScimGraphContext context,
        Guid directory,
        Guid operationId,
        HashSet<ScimResourceKey> affected,
        CancellationToken cancellationToken
    )
    {
        if (affected.Count == 0)
        {
            return;
        }

        using var keys = affected.GetEnumerator();
        var ids = new List<string>(Math.Min(128, affected.Count));

        while (keys.MoveNext())
        {
            ids.Add(keys.Current.Id);

            while (ids.Count < 128
                && keys.MoveNext())
            {
                ids.Add(keys.Current.Id);
            }

            // WHY: SCIM IDs are unique within a directory; one native IN query handles each bounded fanout batch.
            var resources = await context
                .Resources
                .Where(row => row.DirectoryId == directory && ids.Contains(row.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (resources.Count != ids.Count)
            {
                throw new InvalidOperationException("The Host view does not contain every affected SCIM resource.");
            }

            // WHY: Update and journal each materialized resource in the same indexed Host batch.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < resources.Count; index++)
            {
                var resource = resources[index];

                if (!affected.Contains(new ScimResourceKey(resource.Kind, resource.Id)))
                {
                    throw new InvalidOperationException("The Host view changed an affected SCIM resource identity.");
                }

                resource.Revision = checked(resource.Revision + 1);
                context.Journal.Add(
                    new ScimMembershipJournal
                    {
                        OperationId = operationId,
                        DirectoryId = directory,
                        ResourceKind = resource.Kind,
                        ResourceId = resource.Id,
                        Revision = resource.Revision,
                    });
            }

            ids.Clear();
        }
    }

    private static async Task CollectSubjectsAsync(
        GraphEffectSet<GraphReachabilityChange<Guid, ScimResourceKey>> changes,
        HashSet<ScimResourceKey> affected,
        CancellationToken cancellationToken
    )
    {
        // WHY: Retain each affected representation once instead of buffering every changed reachability pair.
        await foreach (var batch in changes
            .Select(pair => pair.Source.Key)
            .ReadBatchesAsync(256, cancellationToken)

            // WHY: ReadBatchesAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            // WHY: Read the current indexed batch completely before the cursor can advance.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < batch.Count; index++)
            {
                affected.Add(batch[index]);
            }
        }
    }
}
