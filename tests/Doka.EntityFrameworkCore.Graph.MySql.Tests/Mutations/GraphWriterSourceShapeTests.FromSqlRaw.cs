namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    /// <summary>Pins the known non-TPH FromSql restriction before native execution.</summary>
    [Theory]
    [MemberData(nameof(NonTphCases))]
    public async Task FromSqlRaw_TptAndTpcRoots_RejectFromSqlBeforeAnyNativeCommand(
        string target,
        string strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = CreateShape(
            fixture,
            strategy == "TPT"
                ? ShapeProfile.Tpt
                : ShapeProfile.Tpc);

        var root = host.Model.FindEntityType(typeof(HierarchyNode))!;
        var derived = host.Model.FindEntityType(typeof(MemberNode))!;
        const string sql = """
            SELECT `StorageId`, `GraphId`, `PublicId`, `TenantId`, `Enabled`, `Deleted`, `Version`, `Payload`,
            `MemberNote`
            FROM `WriterHierarchyMembers`
            """;

        using var observation = fixture.Probe.Observe();

        // Act
        var rootError = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = host
                .Set<HierarchyNode>()
                .FromSqlRaw(sql);
        });

        var derivedError = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = host
                .Set<MemberNode>()
                .FromSqlRaw(sql);
        });

        // Assert
        Assert.Equal(strategy, root.GetMappingStrategy());
        Assert.NotEmpty(root.GetDerivedTypes());
        Assert.Null(root.FindDiscriminatorProperty());
        Assert.Null(derived.FindDiscriminatorProperty());
        var rootFailure = Assert.IsType<InvalidOperationException>(rootError);
        var derivedFailure = Assert.IsType<InvalidOperationException>(derivedError);

        Assert.Contains("FromSqlRaw", rootFailure.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain a discriminator", rootFailure.Message, StringComparison.Ordinal);
        Assert.Contains("FromSqlRaw", derivedFailure.Message, StringComparison.Ordinal);
        Assert.Contains("does not contain a discriminator", derivedFailure.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, fixture.Probe.OpenReaders);
        _output.WriteLine("hierarchy " + strategy + ": both actual hierarchy DbSets rejected before any SQL.");
    }
}
