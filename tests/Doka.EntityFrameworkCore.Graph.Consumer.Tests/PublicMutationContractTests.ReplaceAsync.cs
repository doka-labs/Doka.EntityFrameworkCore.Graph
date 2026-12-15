namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Typed replacement preserves structure and reports a repeated replacement as unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReplaceAsync_Typed_ReplaceReportsRealChangeThenUnchanged(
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
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var data = Writer(host)
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        // Act
        var changed = await data.ReplaceAsync(new ContractData("after", 0), cancellationToken);
        var repeated = await data.ReplaceAsync(new ContractData("after", 0), cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, repeated.Outcome);
        Assert.Equal(reference.Key, stored.Key);
        Assert.Equal("after", stored.Label);
        Assert.Equal(0, stored.Weight);
    }

    /// <summary>Rejects stale transported public versions before a data no-op and preserves stored values.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReplaceAsync_PublicVersion_RoundtripRejectsStaleDataNoop(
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
        var reference = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var data = writer
            .Edge(reference)
            .WithData(PublicContractContext.EdgeData);

        var exported = (await data.ReadVersionAsync(cancellationToken)).Export();
        var imported = writer.ImportEdgeVersion(exported);
        await data
            .IfVersion(imported)
            .UpdateAsync(changes => changes.Set(value => value.Weight, 22), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => data
            .IfVersion(imported)
            .ReplaceAsync(new ContractData("before", 22), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var current = await data.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(22, stored.Weight);
        Assert.NotEqual(exported, current.Export());
    }
}
