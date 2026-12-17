namespace Doka.Graph.Consumer.Tests;

public sealed partial class ScimMembershipConsumerTests
{
    /// <summary>A tracked save must produce the same revisions and journal entries as a Graph-written change.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveAsync_AlternativePath_JournalsOnlyTheChangedGroupLikeChangeAsync(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        var guard = new ScimWriteSetGuard();
        await using var context = database.CreateContext(options => options.AddInterceptors(guard));
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimTrackedMembershipService(context, guard);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.SaveAsync(DirectoryId, Group("A"), "C", false, operation, cancellationToken);
        var groups = await new ScimMembershipService(context)
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedScimMembershipConsumer2, groups.Select(row => row.Value));
        var change = Assert.Single(journal);
        Assert.Equal("C", change.ResourceId);
        Assert.Equal(operation, change.OperationId);
        Assert.Equal(2L, change.Revision);
    }

    /// <summary>A change outside the approved write set must fail before the save sends a command.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveAsync_UnapprovedChange_RejectsTheSaveAndKeepsTheMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        var guard = new ScimWriteSetGuard();
        await using var context = database.CreateContext(options => options.AddInterceptors(guard));
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var other = await context.Resources.SingleAsync(
            row => row.DirectoryId == DirectoryId && row.Id == "B",
            cancellationToken);

        other.DisplayName = "Renamed";
        var service = new ScimTrackedMembershipService(context, guard);

        // Act
        var error = await Record.ExceptionAsync(() => service.SaveAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            cancellationToken));

        context.ChangeTracker.Clear();
        var stored = await context.Memberships.CountAsync(
            row => row.DirectoryId == DirectoryId && row.SubjectId == "A" && row.GroupId == "C",
            cancellationToken);

        // Assert
        Assert.Equal(
            "The save writes a row outside the approved SCIM write set.",
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(1, stored);
        Assert.Same(transaction.GetDbTransaction(), context.Database.CurrentTransaction?.GetDbTransaction());
    }

    /// <summary>A replaced batch preparer must not let a guarded context save without its check.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveAsync_ReplacedBatchPreparer_RejectsTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        var guard = new ScimWriteSetGuard();
        await using var context = database.CreateContext(options => options
            .AddInterceptors(guard)
            .ReplaceService<ICommandBatchPreparer, SilentPreparer>());

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimTrackedMembershipService(context, guard);

        // Act
        var error = await Record.ExceptionAsync(() => service.SaveAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            cancellationToken));

        // Assert
        Assert.Contains(
            "exact scoped wrappers",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    /// <summary>Stands for an application's own batch preparer that would send commands without the guard.</summary>
    [UsedImplicitly]
    private sealed class SilentPreparer : ICommandBatchPreparer
    {
        public IEnumerable<ModificationCommandBatch> BatchCommands(
            IList<IUpdateEntry> entries,
            IUpdateAdapter updateAdapter
        ) => [];

        public IEnumerable<ModificationCommandBatch> CreateCommandBatches(
            IEnumerable<IReadOnlyModificationCommand> commandSet,
            bool moreCommandSets
        ) => [];

        public void ResetState() { }

        public Task ResetStateAsync(
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }
}
