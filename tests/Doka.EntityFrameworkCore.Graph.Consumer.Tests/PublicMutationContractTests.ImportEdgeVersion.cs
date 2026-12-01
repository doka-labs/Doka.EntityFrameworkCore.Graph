namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>A proof imports for its own role only; edited bytes and another role report the proof code.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ImportEdgeVersion_PublicVersion_RejectsEditedAndForeignRoleProofs(
        string target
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
        var reference = await writer
            .WithData(PublicContractContext.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ContractData("before", 11), cancellationToken);

        var exported = (await writer
                .Edge(reference)
                .WithData(PublicContractContext.EdgeData)
                .ReadVersionAsync(cancellationToken))
            .Export();

        // Act
        var imported = Record.Exception(() => writer.ImportEdgeVersion(exported));
        var edited = Record.Exception(() => writer.ImportEdgeVersion(exported.AsMemory(0, exported.Length - 1)));
        var foreignRole = Record.Exception(() => writer.ImportNodeVersion(exported));

        // Assert
        Assert.Null(imported);
        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(edited)
                .Code);

        Assert.Equal(
            GraphErrorCode.InvalidVersionProof,
            Assert.IsType<GraphException>(foreignRole)
                .Code);
    }
}
