namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScimConsumerTests
{
    /// <summary>A guarded tracked save must report the same revisions and journal entries as a Graph-written change.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveAsync_PublicScim_TrackedChangePreservesAlternativePathAndExactHostRevision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var guard = new ScimWriteSetGuard();
        await using var host = database.CreateContext<ScimGraphContext>(options => new ScimGraphContext(
            new DbContextOptionsBuilder<ScimGraphContext>(options).AddInterceptors(guard)
                .Options));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimTrackedMembershipService(host, guard);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.SaveAsync(DirectoryId, Group("A"), "C", false, operation, cancellationToken);
        var reached = await new ScimMembershipService(host)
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
}
