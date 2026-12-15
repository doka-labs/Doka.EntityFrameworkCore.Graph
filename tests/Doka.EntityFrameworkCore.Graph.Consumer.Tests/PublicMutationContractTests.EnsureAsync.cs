namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Graph-owned participation can be ensured, versioned and withdrawn through public methods.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task EnsureAsync_PublicNodeLifecycle_PreservesNoopAndAdvancesIncarnation(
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
        var node = writer.Node(9L);

        // Act
        var added = await node.EnsureAsync(cancellationToken);
        var version = await node.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportNodeVersion(version.Export());
        var repeated = await node
            .IfVersion(imported)
            .EnsureAsync(cancellationToken);

        var removed = await node
            .IfVersion(imported)
            .RemoveAsync(cancellationToken);

        await node.EnsureAsync(cancellationToken);
        var recreated = await node.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => node
            .IfVersion(imported)
            .RemoveAsync(cancellationToken));

        var storedNodes = await host.Nodes.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.NotEqual(version.Export(), recreated.Export());
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(4, storedNodes);
    }
}
