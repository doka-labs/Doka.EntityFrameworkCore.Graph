namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>
    /// Instance relationship clearing retains nodes and remains version-conditional through public tokens.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ClearEdgesAsync_PublicInstance_ClearPreservesNodesAndInvalidatesOldInstanceVersion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = Writer(host);
        await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), cancellationToken);
        await writer.CreateEdgeAsync(new EdgeInput<long>(2, 3), cancellationToken);
        var instance = writer.Instance;
        var version = await instance.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportInstanceVersion(version.Export());

        // Act
        var cleared = await instance
            .IfVersion(imported)
            .ClearEdgesAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => instance
            .IfVersion(imported)
            .ClearEdgesAsync(cancellationToken));

        var edges = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, cleared.Removed);
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(0, edges);
        Assert.Equal(3, nodes);
    }
}
