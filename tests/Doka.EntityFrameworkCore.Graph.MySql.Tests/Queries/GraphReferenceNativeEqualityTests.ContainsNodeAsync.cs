namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceNativeEqualityTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_UnknownAliasComparison_DoesNotDisableTheNativeLocalKeyQueryRoute(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var equal = await NativeEqualAsync(context, "same", "SAME", "utf8mb4_unicode_ci", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO ReferenceTextNodes (Id, GraphId) VALUES (17, {0})",
            new object[] { "same" },
            cancellationToken);

        await using var consumer = database.CreateContext();
        await using var transaction = await consumer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = consumer
            .Graph<TextGraph>()
            .InGraph(new TextKey("SAME"));

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph.ContainsNodeAsync(17, cancellationToken);

        // Assert
        Assert.True(equal);
        Assert.True(exists);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("ReferenceTextNodes", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
