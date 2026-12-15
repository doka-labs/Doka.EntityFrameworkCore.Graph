namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>A typed selected-field update preserves data not selected by the caller.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task UpdateAsync_Typed_UpdateChangesOnlySelectedDataAndPreservesIdentity(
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

        var reference = await Writer(host)
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("preserved", 11), cancellationToken);

        GraphDataMutation<ContractData> data = Writer(host)
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        // Act
        var receipt = await data.UpdateAsync(changes => changes.Set(value => value.Weight, 0), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(reference.Key, stored.Key);
        Assert.Equal("preserved", stored.Label);
        Assert.Equal(0, stored.Weight);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(2L, stored.Target);
    }
}
