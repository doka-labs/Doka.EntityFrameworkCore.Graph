namespace Doka.Graph.Scim.Consumer;

/// <summary>Changes memberships as tracked rows of one Host save that a write-set guard checks.</summary>
/// <remarks>
/// <see cref="ScimMembershipService.ChangeAsync" /> lets Graph write the edge. This service lets the application save
/// its own tracked membership row instead; Graph derives the delta from the saved edge change, and the guard rejects
/// every command outside the approved write set. Both produce the same revisions and journal entries.
/// </remarks>
public sealed class ScimTrackedMembershipService
{
    private readonly ScimGraphContext _context;
    private readonly ScimWriteSetGuard _guard;

    /// <summary>Initializes the service with the borrowed Host context and the guard registered with it.</summary>
    /// <param name="context">The Host unit of work; the caller owns its transaction and commit.</param>
    /// <param name="guard">The guard that the options of <paramref name="context" /> register.</param>
    public ScimTrackedMembershipService(
        ScimGraphContext context,
        ScimWriteSetGuard guard
    )
    {
        _context = context;
        _guard = guard;
    }

    /// <summary>Saves one direct membership change, its affected revisions and journal entries.</summary>
    /// <param name="directory">The isolated directory.</param>
    /// <param name="subject">The member, including its resource kind and opaque ID.</param>
    /// <param name="groupId">The opaque containing Group ID.</param>
    /// <param name="add">True to ensure membership; false to remove it.</param>
    /// <param name="operationId">The Host correlation for journal consumers.</param>
    /// <param name="cancellationToken">The caller's cancellation signal.</param>
    /// <returns>The verified operation receipt, independently of the caller's later commit.</returns>
    /// <remarks>
    /// Other tracked changes of the context make the save fail before its first command. After a failure, the Host
    /// coordinates its tracked entries or discards the unit of work.
    /// </remarks>
    public async Task<GraphGroupReceipt> SaveAsync(
        Guid directory,
        ScimResourceKey subject,
        string groupId,
        bool add,
        Guid operationId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(groupId);
        var stored = await _context
            .Memberships
            .SingleOrDefaultAsync(
                row => row.DirectoryId == directory
                    && row.SubjectKind == subject.Kind
                    && row.SubjectId == subject.Id
                    && row.GroupId == groupId,
                cancellationToken)
            .ConfigureAwait(false);

        if (add && stored is null)
        {
            _context.Memberships.Add(
                new ScimMembership
                {
                    DirectoryId = directory,
                    SubjectKind = subject.Kind,
                    SubjectId = subject.Id,
                    GroupId = groupId,
                });
        }
        else if (!add
            && stored is not null)
        {
            _context.Memberships.Remove(stored);
        }

        var writer = _context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural()
            .Mutations();

        using var approval = _guard.Approve(directory, subject, groupId, add);

        return await writer
            .WithReachabilityDelta(ScimRepresentationRevisions.Request(writer))
            .WithDirectChanges()
            .SaveChangesAsync(
                _context.SaveChangesAsync,
                async (effects, callbackCancellationToken) =>
                {
                    await ScimRepresentationRevisions
                        .StageAsync(_context, directory, operationId, effects, callbackCancellationToken)
                        .ConfigureAwait(false);

                    await _context
                        .SaveGraphHostChangesAsync(_context.SaveChangesAsync, callbackCancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }
}
