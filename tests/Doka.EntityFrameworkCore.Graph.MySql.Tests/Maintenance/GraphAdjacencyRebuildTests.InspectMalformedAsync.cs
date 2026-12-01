namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyRebuildTests
{
    /// <summary>Malformed authoritative kinds are diagnosed even before any derived generation exists.</summary>
    [Theory]
    [MemberData(nameof(AuthoritativeProblems))]
    public async Task InspectMalformedAsync_UninitializedValidationAndPreview_InspectAuthoritativeStructure(
        string target,
        string layout,
        bool named,
        string problem
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var corruption = problem switch
        {
            "kind" => "UPDATE `MaintOriginals` SET `Kind` = 'Z' WHERE `GraphId` = 7 AND `Kind` = 'D'",
            "absent-endpoint" => "DELETE FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'second'",
            "filtered-endpoint" => """
                UPDATE `MaintNodes` SET `Payload` = 'exclude' WHERE `GraphId` = 7 AND `Id` = 'second'
                """,
            _ => throw new InvalidOperationException("The authoritative fixture problem is unknown."),
        };

        await MaintenanceFixture.ExecuteAsync(context, corruption, cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await InspectMalformedAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await InspectMalformedAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.False(result.Valid);
        Assert.Equal(GraphRebuildReadiness.Blocked, result.Readiness);
        Assert.Contains(
            problem is "kind"
                ? GraphValidationCode.EdgeIdentity
                : GraphValidationCode.ReferenceIntegrity,
            result.Codes);

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
