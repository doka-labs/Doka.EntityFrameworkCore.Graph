namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Typed structural exchange reports actual replacement identities and supplied creation data.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ReplaceWithNewAsync_TypedExchange_ReplacesTheAddressedOriginalOnly(
        string target,
        int variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var previous = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("old", 11), cancellationToken);

        var parallel = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("parallel", 22), cancellationToken);

        var named = Guid.NewGuid();
        var data = writer
            .Edge(previous)
            .WithData(PublicContractContext.EdgeData);

        if (variant == 2)
        {
            await writer
                .WithData(PublicContractContext.EdgeData)
                .AddNamedEdgeAsync(
                    named,
                    new EdgeInput<long>(2, 3),
                    new ContractData("new", 0),
                    cancellationToken);
        }

        // Act
        var receipt = variant == 1
            ? await data.ReplaceWithNewAsync(new EdgeInput<long>(2, 3), new ContractData("new", 0), cancellationToken)
            : await data.ReplaceWithNamedAsync(
                named,
                new EdgeInput<long>(2, 3),
                new ContractData("new", 0),
                cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(
            variant == 2
                ? GraphAddOutcome.AlreadyPresent
                : GraphAddOutcome.Added,
            receipt.ReplacementOutcome);

        Assert.Equal(previous.Key, receipt.Previous.Key);
        Assert.NotEqual(previous.Key, receipt.Current.Key);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, row => row.Key == parallel.Key && row.Label == "parallel");
        Assert.Contains(
            stored,
            row => row.Key == receipt.Current.Key
                && row is { Source: 2, Target: 3, Label: "new", Weight: 0 });

        Assert.DoesNotContain(stored, row => row.Key == previous.Key);

        if (variant != 1)
        {
            Assert.Equal(named, receipt.Current.Key);
        }
    }
}
