namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScimConsumerTests
{
    /// <summary>Removing one route preserves both composite coordinates and the subject's alternative path.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_UnfilteredCompositeDelta_ReportsOnlyTheDisconnectedGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        var writer = host
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations();

        await using var transaction = await host.Database.BeginTransactionAsync(
            writer.RequiredIsolation,
            cancellationToken);

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        List<GraphReachabilityChange<Guid, ScimResourceKey>> added = [];
        List<GraphReachabilityChange<Guid, ScimResourceKey>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(delta)
            .ExecuteAsync(
                async (group, writeCancellationToken) =>
                    await group
                        .Edge(Group("A"), Group("C"))
                        .RemoveAsync(writeCancellationToken),
                async (effects, readCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.ToListAsync(readCancellationToken);
                    removed = await effects.Reachability.Removed.ToListAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal(ProviderTarget.MutationIsolation, writer.RequiredIsolation);
        Assert.False(writer.HasMappedChangeJournal);
        Assert.Empty(added);
        Assert.Equal(2, removed.Count);
        Assert.All(removed, change => Assert.Equal(Group("A"), change.Source.Key));
        Assert.Equal(
            [Group("C"), Group("D")],
            removed
                .Select(change => change.Target.Key)
                .OrderBy(key => key.Id, StringComparer.Ordinal));
    }

    /// <summary>An alternative membership path avoids false resource revocation and revision changes.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScim_ChangePreservesAlternativePathAndExactHostRevision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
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

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var revision = await host
            .Resources
            .Where(row => row.DirectoryId == DirectoryId && row.Id == Subject.Id)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedProviderScimConsumer2, reached.Select(row => row.Value));
        var entry = Assert.Single(journal);
        Assert.Equal("C", entry.ResourceId);
        Assert.Equal(operation, entry.OperationId);
        Assert.Equal(2L, entry.Revision);
        Assert.Equal(1L, revision);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Removing the final path publishes exactly the affected User and Group representations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimLastPath_ChangePublishesNetDeltaAndHostSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, alternativePath: false);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .OrderBy(row => row.ResourceKind)
            .ThenBy(row => row.ResourceId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, reached.Select(row => row.Value));
        Assert.Equal(new[] { Subject.Id, "C" }, journal.Select(row => row.ResourceId));
        Assert.All(journal, row => Assert.Equal(2L, row.Revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>An idempotent addition preserves representation revisions and journal entries.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimExistingMembership_PreservesNoop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            Subject,
            "A",
            true,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var journal = await host.Journal.LongCountAsync(cancellationToken);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(0L, journal);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
    }

    /// <summary>A failure after Host persistence restores membership, derived state and publication data.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimFailedHostPublication_RollsBackTheEntireGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
        var expected = new InvalidOperationException("SCIM publication failed after Host persistence.");

        // Act
        var failure = await Record.ExceptionAsync(() => service.ChangeAsync(
            DirectoryId,
            Subject,
            "C",
            true,
            Guid.NewGuid(),
            async callbackCancellationToken =>
            {
                // WHY: ChangeAsync awaits this save hook and the mutation group before the captured Host is disposed.
                // ReSharper disable once AccessToDisposedClosure
                await host.SaveGraphHostChangesAsync(

                    // WHY: ChangeAsync awaits this save callback before the captured Host is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.SaveChangesAsync,
                    callbackCancellationToken);

                throw expected;
            },
            cancellationToken));

        host.ChangeTracker.Clear();
        var direct = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host.Journal.LongCountAsync(cancellationToken);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(s_expectedProviderScimConsumer1, direct.Select(row => row.Value));
        Assert.Equal(0L, journal);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
