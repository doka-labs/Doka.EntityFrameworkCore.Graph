namespace Doka.Graph.Scim.Consumer;

/// <summary>Connects public graph operations to Host-owned SCIM views and representation revisions.</summary>
public sealed class ScimMembershipService
{
    private readonly ScimGraphContext _context;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="context">The Host unit of work; the caller owns its transaction and commit.</param>
    public ScimMembershipService(
        ScimGraphContext context
    )
    {
        _context = context;
    }

    /// <summary>Describes the default direct groups view without loading Host entities.</summary>
    /// <param name="directory">The isolated tenant/source directory.</param>
    /// <param name="subject">The complete opaque resource identity.</param>
    /// <returns>A composable native query with current Host display data.</returns>
    public GraphQuery<ScimGroupMembership> DirectGroups(
        Guid directory,
        ScimResourceKey subject
    )
    {
        var graph = _context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural();

        return graph
            .OutgoingNeighborsOf(subject)
            .Where(node => node.Key.Kind == ScimResourceKinds.Group)
            .HostJoin(
                _context.Resources.Where(resource => resource.DirectoryId == directory),
                node => node.Key,
                resource => new ScimResourceKey(resource.Kind, resource.Id),
                (node, resource) => new ScimGroupMembership(resource.Id, resource.DisplayName, true));
    }

    /// <summary>Describes the explicitly requested transitive view, deduplicated with direct precedence.</summary>
    /// <param name="directory">The isolated tenant/source directory.</param>
    /// <param name="subject">The complete opaque resource identity.</param>
    /// <returns>A composable native query; cycles and alternative paths are handled by Graph.</returns>
    public GraphQuery<ScimGroupMembership> TransitiveGroups(
        Guid directory,
        ScimResourceKey subject
    )
    {
        var graph = _context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural();

        return graph
            .ReachableFrom(subject)
            .Where(node => node.Key.Kind == ScimResourceKinds.Group)
            .SelectConnections()
            .HostJoin(
                _context.Resources.Where(resource => resource.DirectoryId == directory),
                connection => connection.Node.Key,
                resource => new ScimResourceKey(resource.Kind, resource.Id),
                (connection, resource) => new ScimGroupMembership(
                    resource.Id,
                    resource.DisplayName,
                    connection.IsDirect));
    }

    /// <summary>Changes one direct membership and saves affected revisions and journal entries atomically.</summary>
    /// <param name="directory">The isolated directory.</param>
    /// <param name="subject">The member, including its resource kind and opaque ID.</param>
    /// <param name="groupId">The opaque containing Group ID.</param>
    /// <param name="add">True to ensure membership; false to remove it.</param>
    /// <param name="operationId">The Host correlation for journal consumers.</param>
    /// <param name="beforeSave">Optional Host validation; failures roll back the complete operation.</param>
    /// <param name="cancellationToken">The caller's cancellation signal.</param>
    /// <returns>The verified operation receipt, independently of the caller's later commit.</returns>
    /// <remarks>After failure, the Host coordinates tracked entries or discards the unit of work.</remarks>
    public Task<GraphGroupReceipt> ChangeAsync(
        Guid directory,
        ScimResourceKey subject,
        string groupId,
        bool add,
        Guid operationId,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task>? beforeSave,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(groupId);
        var group = new ScimResourceKey(ScimResourceKinds.Group, groupId);
        var writer = _context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .Sources(node => node.Key.Kind != ScimResourceKinds.Group)
            .Targets(node => node.Key.Kind == ScimResourceKinds.Group);

        return writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    if (add)
                    {
                        await children
                            .AddEdgeAsync(subject, group, callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await children
                            .Edge(subject, group)
                            .RemoveAsync(callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                },
                async (effects, callbackCancellationToken) =>
                {
                    // WHY: The declared nopad binary ID collation has the same equality as these opaque keys.
                    var affected = new HashSet<ScimResourceKey>();
                    await CollectSubjectsAsync(effects.Reachability!.Added, affected, callbackCancellationToken)
                        .ConfigureAwait(false);

                    await CollectSubjectsAsync(effects.Reachability.Removed, affected, callbackCancellationToken)
                        .ConfigureAwait(false);

                    await foreach (var batch in effects.DirectEdges!
                        .ReadBatchesAsync(256, callbackCancellationToken)

                        // WHY: ReadBatchesAsync already receives the same token;
                        // keep the enumeration cancellation contract explicit.
                        // ReSharper disable once RedundantWithCancellation
                        .WithCancellation(callbackCancellationToken)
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

                    await StageRevisionsAsync(directory, operationId, affected, callbackCancellationToken)
                        .ConfigureAwait(false);

                    if (beforeSave is { } validate)
                    {
                        await validate(callbackCancellationToken)
                            .ConfigureAwait(false);
                    }

                    await _context
                        .SaveGraphHostChangesAsync(_context.SaveChangesAsync, callbackCancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken);
    }

    private async Task StageRevisionsAsync(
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
            var resources = await _context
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
                _context.Journal.Add(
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
