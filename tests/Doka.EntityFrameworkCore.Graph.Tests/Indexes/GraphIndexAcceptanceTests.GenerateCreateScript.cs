namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    [Fact]
    public void GenerateCreateScript_ActiveTemporalOwnerPathsAndNativeDdl_AreCreatedWithoutDatabaseIo()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var ddl = context.Database.GenerateCreateScript();
        var model = context.Model;
        _output.WriteLine(ddl);

        // Assert
        Assert.Contains("CREATE TABLE `FixedInstanceProofs`", ddl, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE `FixedNodeProofs`", ddl, StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY", ddl, StringComparison.Ordinal);
        Assert.Contains("datetime(6)", ddl, StringComparison.Ordinal);
        Assert.Matches(@"ENGINE\s*=\s*InnoDB", ddl);
        Assert.Contains("FOREIGN KEY (`GraphId`, `FromId`)", ddl, StringComparison.Ordinal);
        Assert.Contains(
            model
                .FindEntityType(typeof(EdgeWindow))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdEdgeIdFromUtc));

        Assert.Contains(
            model
                .FindEntityType(typeof(RuleExclusion))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdRuleIdFromUtc));

        Assert.Contains(
            model
                .FindEntityType(typeof(DurationRow))!
                .GetIndexes(),
            index =>
                Names(index.Properties)
                    .Take(3)
                    .SequenceEqual(s_namesGraphIdEdgeIdFromUtc));

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
