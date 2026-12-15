namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVirtualGraphDomainTests
{
    /// <summary>A false native comparison cannot turn a virtual source into a participating graph.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ContainsNodeAsync_UnrelatedGraphScope_IsRejectedBeforeNodeParticipation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DomainContext>(options => new DomainContext(options));
        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("other", 7));

        // Act
        var failure = await Record.ExceptionAsync(() => graph.ContainsNodeAsync(1L, cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
