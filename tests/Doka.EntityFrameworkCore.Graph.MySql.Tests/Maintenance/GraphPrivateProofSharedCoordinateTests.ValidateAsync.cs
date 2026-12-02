namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofSharedCoordinateTests
{
    /// <summary>
    /// Counts the foreign private row once without turning one matching alternate key into a reverse owner.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ValidateAsync_PrivateSharedColumnValidation_PreservesAllEndpointUses(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<SharedProofGraph>()
            .InGraph(7L)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs },
                cancellationToken);

        // Assert
        Assert.Equal(GraphValidationAreas.VersionProofs, report.ValidatedAreas);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        Assert.Equal(
            GraphValidationCode.VersionProof,
            Assert.Single(report.Findings)
                .Code);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                s_expectedStringSharedProofNodesSharedProofEdgesSharedProofStorage.Any(table =>
                    command.Sql.StartsWith($$"""INSERT INTO `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""UPDATE `{{table}}`""", StringComparison.Ordinal)
                    || command.Sql.StartsWith($$"""DELETE FROM `{{table}}`""", StringComparison.Ordinal)));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
