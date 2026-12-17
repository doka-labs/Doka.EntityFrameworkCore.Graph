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

        return writer
            .WithReachabilityDelta(ScimRepresentationRevisions.Request(writer))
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
                    await ScimRepresentationRevisions
                        .StageAsync(_context, directory, operationId, effects, callbackCancellationToken)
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
}
