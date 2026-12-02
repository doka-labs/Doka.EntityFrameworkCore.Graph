namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderConsumerTests
{
    /// <summary>Direct additions update the SCIM view and journal even when reachability is unchanged.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_ScimService_ChangesDirectnessAndJournalsActualHostRepresentations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ScimGraphContext>(options => new ScimGraphContext(options));
        await SeedScimAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.ChangeAsync(
            s_directoryId,
            s_user,
            "B",
            true,
            operation,
            beforeSave: null,
            cancellationToken: cancellationToken);

        var direct = await service
            .DirectGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(cancellationToken);

        var transitive = await service
            .TransitiveGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var revisions = await host
            .Resources
            .AsNoTracking()
            .ToDictionaryAsync(
                row => row.Id,
                row => row.Revision,
                cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedProviderConsumer1, direct.Select(group => group.Value));
        Assert.Equal(s_expectedProviderConsumer1, transitive.Select(group => group.Value));
        Assert.All(transitive, group => Assert.True(group.IsDirect));
        Assert.Equal(
            new[] { "B", s_user.Id }.Order(StringComparer.Ordinal),
            journal
                .Select(row => row.ResourceId)
                .Order(StringComparer.Ordinal));

        Assert.All(journal, row => Assert.Equal(operation, row.OperationId));
        Assert.Equal(2L, revisions[s_user.Id]);
        Assert.Equal(2L, revisions["B"]);
        Assert.Equal(1L, revisions["A"]);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A failing SCIM publication restores saved Host revisions, journal, membership and adjacency.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_ScimServiceFailureAfterHost_SaveRestoresTheCompleteConsumerOperation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ScimGraphContext>(options => new ScimGraphContext(options));
        await SeedScimAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
        var failure = new InvalidOperationException("The consumer rejected its saved publication.");

        // Act
        var observed = await Record.ExceptionAsync(() => service.ChangeAsync(
            s_directoryId,
            s_user,
            "B",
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

                throw failure;
            },
            cancellationToken));

        host.ChangeTracker.Clear();
        var direct = await service
            .DirectGroups(s_directoryId, s_user)
            .ToListAsync(cancellationToken);

        var transitive = await service
            .TransitiveGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(cancellationToken);

        var journalCount = await host.Journal.LongCountAsync(cancellationToken);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        var originals = await host.Memberships.LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(failure, observed);
        Assert.Equal(
            "A",
            Assert.Single(direct)
                .Value);

        Assert.Equal(s_expectedProviderConsumer1, transitive.Select(group => group.Value));
        Assert.Equal(s_expectedProviderConsumer2, transitive.Select(group => group.IsDirect));
        Assert.Equal(0L, journalCount);
        Assert.Equal(2L, originals);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
