namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVirtualGraphDomainTests
{
    /// <summary>Independent scopes compose without sharing or overwriting typed scalar parameter values.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_TwoNativeGraphScopes_KeepIndependentParameterBindings(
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

        var alpha = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("alpha", 7));

        var beta = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("beta", 7));

        // Act
        var forward = await alpha
            .Nodes
            .WhereExists(beta.Nodes, (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var reverse = await beta
            .Nodes
            .WhereExists(alpha.Nodes, (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, forward.Order());
        Assert.Equal(new long[] { 1, 2 }, reverse.Order());
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
