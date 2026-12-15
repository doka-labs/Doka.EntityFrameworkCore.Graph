namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVirtualGraphDomainTests
{
    /// <summary>Closed Graph scalar receipts do not authorize an arbitrary Host scalar SQL relation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LongCountAsync_UnknownHostScalarSqlRoot_RemainsUnqualified(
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

        var unknown = host.Database.SqlQueryRaw<long>("SELECT 7 AS \"Value\"");
        var joined = host
            .Set<DomainNode>()
            .Join(unknown, row => row.Id, id => id, (row, id) => row);

        var graph = host
            .Graph<DomainGraph>()
            .InGraph(new DomainScope("alpha", 7));

        var query = graph
            .Host(joined)
            .GraphWhereExists(graph.Nodes, (row, node) => row.Id == node.Key);

        // Act
        var failure = await Record.ExceptionAsync(() => query.LongCountAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
