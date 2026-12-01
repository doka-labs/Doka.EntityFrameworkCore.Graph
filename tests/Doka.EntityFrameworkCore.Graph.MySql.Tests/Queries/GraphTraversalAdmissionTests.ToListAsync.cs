namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTraversalAdmissionTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_SharedMaterializationObserver_KeepsPositiveCountsIsolatedBetweenDatabases(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var second = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(first, cancellationToken);
        await GraphDirectReadTests.SeedLiteralAsync(second, cancellationToken);
        await using var firstContext = first.CreateContext();
        await using var secondContext = second.CreateContext();
        using var firstObservation = first.Probe.Observe();

        // Act
        var firstRows = await firstContext
            .Set<NativeNode>()
            .AsNoTracking()
            .OrderBy(row => row.StorageId)
            .Take(1)
            .ToListAsync(cancellationToken);

        List<NativeNode> secondRows;

        using (second.Probe.Observe())
        {
            secondRows = await secondContext
                .Set<NativeNode>()
                .AsNoTracking()
                .OrderBy(row => row.StorageId)
                .Take(1)
                .ToListAsync(cancellationToken);
        }

        // Assert
        Assert.Single(firstRows);
        Assert.Single(secondRows);
        Assert.Equal(1, first.Probe.HostConstructions);
        Assert.Equal(1, second.Probe.HostConstructions);
        Assert.Equal(1, first.Probe.HostMaterializations);
        Assert.Equal(1, second.Probe.HostMaterializations);
        Assert.NotEqual(first.Name, second.Name);
        Assert.Equal(0, first.Probe.OpenReaders);
        Assert.Equal(0, second.Probe.OpenReaders);
    }
}
