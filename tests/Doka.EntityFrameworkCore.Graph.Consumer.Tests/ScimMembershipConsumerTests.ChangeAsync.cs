namespace Doka.Graph.Consumer.Tests;

public sealed partial class ScimMembershipConsumerTests
{
    /// <summary>Removing one path preserves another path and avoids false representation revocations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_AlternativePath_SurvivesAndOnlyChangedGroupIsJournaled(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            operation,
            beforeSave: null,
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var revision = await context
            .Resources
            .Where(row => row.DirectoryId == DirectoryId && row.Id == UserKey.Id)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedScimMembershipConsumer2, groups.Select(row => row.Value));
        var change = Assert.Single(journal);
        Assert.Equal("C", change.ResourceId);
        Assert.Equal(ScimResourceKinds.Group, change.ResourceKind);
        Assert.Equal(operation, change.OperationId);
        Assert.Equal(2L, change.Revision);
        Assert.Equal(1L, revision);
    }

    /// <summary>Removing the last contribution updates every affected resource kind from the exact net delta.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_LastPathRemoval_FansOutUserRevisionAndJournal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken, alternativePath: false);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .OrderBy(row => row.ResourceKind)
            .ThenBy(row => row.ResourceId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedScimMembershipConsumer1, groups.Select(row => row.Value));
        Assert.Equal(new[] { UserKey.Id, "C" }, journal.Select(row => row.ResourceId));
        Assert.All(journal, row => Assert.Equal(2L, row.Revision));
    }

    /// <summary>Updates the groups representation on directness changes with an empty reachability delta.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_DirectMembershipPrecedence_ChangesWithoutLosingIndirectMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken, directC: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(
            Assert.Single(groups, row => row.Value == "C")
                .IsDirect);

        Assert.Equal(4, groups.Count);
        Assert.Equal(2, journal.Count);
        Assert.Contains(journal, row => row.ResourceKind == ScimResourceKinds.User && row.ResourceId == UserKey.Id);
        Assert.Contains(journal, row => row is { ResourceKind: ScimResourceKinds.Group, ResourceId: "C" });
    }

    /// <summary>Idempotent membership additions leave revisions and the publication journal unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_ExistingMembership_IsANoopForHostRepresentations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "A",
            true,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var journalCount = await context.Journal.LongCountAsync(cancellationToken);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(0L, journalCount);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
    }

    /// <summary>Restores membership, adjacency, revisions and journal after a saved Host change fails.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_FailedPublication_RollsBackSavedHostChangesAndMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);
        var failure = new InvalidOperationException("Host publication failed.");

        // Act
        var actual = await Record.ExceptionAsync(() => service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            true,
            Guid.NewGuid(),
            async callbackCancellationToken =>
            {
                // WHY: ChangeAsync awaits this Host callback and save completion before the context is disposed.
                // ReSharper disable once AccessToDisposedClosure
                await context.SaveGraphHostChangesAsync(

                    // WHY: ChangeAsync awaits this save callback before the context is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    context.SaveChangesAsync,
                    callbackCancellationToken);

                throw failure;
            },
            cancellationToken));

        context.ChangeTracker.Clear();
        var groups = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journalCount = await context.Journal.LongCountAsync(cancellationToken);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Same(failure, actual);
        Assert.Equal(s_expectedScimMembershipConsumer1, groups.Select(row => row.Value));
        Assert.Equal(0L, journalCount);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
