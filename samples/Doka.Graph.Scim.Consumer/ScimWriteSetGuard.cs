namespace Doka.Graph.Scim.Consumer;

/// <summary>Lets a save write only the membership change that one operation approved and its new revisions.</summary>
/// <remarks>
/// <para>
/// Register one instance per context with <c>AddInterceptors</c>. Graph calls it once before the first command of
/// every save and before every command batch with the entries of that batch. While it is registered, Graph rejects a
/// save whose command services are replaced or wrapped, so no command of the context bypasses it.
/// </para>
/// <para>
/// The guard checks nothing outside an approval. The application decides which operations approve a write set.
/// </para>
/// </remarks>
public sealed class ScimWriteSetGuard : IGraphSaveCommandsInterceptor
{
    private WriteSet? _approval;

    /// <inheritdoc />
    public void SavingCommands(
        DbContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        if (_approval is not { } approval)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Unchanged or EntityState.Detached)
                && !approval.Allows(entry, entry.State))
            {
                throw Rejected();
            }
        }
    }

    /// <inheritdoc />
    public void ExecutingBatch(
        DbContext context,
        IReadOnlyList<IUpdateEntry> entries
    )
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (_approval is not { } approval)
        {
            return;
        }

        // WHY: Code that runs during the save can change an entry after EF Core built its command. The command is
        // still in the batch, so an entry passes only in a state that its approval allows.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];

            if (!approval.Allows(entry.ToEntityEntry(), entry.EntityState))
            {
                throw Rejected();
            }
        }
    }

    /// <summary>Approves one membership change, the new revisions and the journal entries of its directory.</summary>
    /// <param name="directory">The isolated directory of the change.</param>
    /// <param name="subject">The member, including its resource kind and opaque ID.</param>
    /// <param name="groupId">The opaque containing Group ID.</param>
    /// <param name="add">True if the membership is added; false if it is removed.</param>
    /// <returns>The approval, which ends when it is disposed.</returns>
    /// <exception cref="InvalidOperationException">Another approval is still active.</exception>
    public IDisposable Approve(
        Guid directory,
        ScimResourceKey subject,
        string groupId,
        bool add
    )
    {
        ArgumentNullException.ThrowIfNull(groupId);

        if (_approval is not null)
        {
            throw new InvalidOperationException("Another SCIM write set is still approved.");
        }

        var approval = new WriteSet(directory, subject, groupId, add);
        _approval = approval;

        return new Release(this, approval);
    }

    private static InvalidOperationException Rejected() => new(
        "The save writes a row outside the approved SCIM write set.");

    private sealed class Release : IDisposable
    {
        private readonly WriteSet _approval;
        private readonly ScimWriteSetGuard _owner;

        internal Release(
            ScimWriteSetGuard owner,
            WriteSet approval
        )
        {
            _owner = owner;
            _approval = approval;
        }

        public void Dispose()
        {
            if (ReferenceEquals(_owner._approval, _approval))
            {
                _owner._approval = null;
            }
        }
    }

    private sealed record WriteSet(
        Guid Directory,
        ScimResourceKey Subject,
        string GroupId,
        bool Add
    )
    {
        internal bool Allows(
            EntityEntry entry,
            EntityState state
        ) => entry.Entity switch
        {
            ScimMembership membership => state
                == (Add
                    ? EntityState.Added
                    : EntityState.Deleted)
                && membership.DirectoryId == Directory
                && membership.SubjectKind == Subject.Kind
                && string.Equals(membership.SubjectId, Subject.Id, StringComparison.Ordinal)
                && string.Equals(membership.GroupId, GroupId, StringComparison.Ordinal),
            ScimResource resource => state == EntityState.Modified
                && resource.DirectoryId == Directory
                && entry.Properties.All(property => !property.IsModified
                    || property.Metadata.Name == nameof(ScimResource.Revision)),
            ScimMembershipJournal journal => state == EntityState.Added && journal.DirectoryId == Directory,
            _ => false,
        };
    }
}
