namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Requires authentic native structural flags despite a replaced EF result reader.</summary>
    [Theory]
    [MemberData(nameof(NativeStructureReaders))]
    public async Task ValidateAsync_NativeStructuralFlags_CannotBeForgedByAHostReader(
        string target,
        bool forge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var synthetic = new SyntheticStructureResult(forge);
        await using var host = database.CreateContext(interceptor: synthetic);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlEdges` (`Tenant`, `Id`, `From`, `To`) VALUES ('ALPHA',10,1,1)""",
            cancellationToken);

        var nativeSelf = await MaintenanceFixture.ScalarAsync(
            host,
            """SELECT (`From` <=> `To`) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` = 10""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<SourceControlGraph>()
            .InGraph("ALPHA");

        Assert.ThrowsAny<GraphException>(() => GraphArcSet.Create(
            GraphBinding.Create(host, typeof(SourceControlGraph))
                .Descriptor.Rules,
            EdgeKind.Directed,
            true));

        using var observation = database.Probe.Observe();

        // Act
        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, nativeSelf);
        Assert.False(report.IsValid);
        Assert.Contains(report.Findings, finding => finding.Code is GraphValidationCode.EdgeIdentity);
        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        var reader = Assert.IsType<MaintenanceReader>(synthetic.Reader);
        Assert.True(reader.InnerDisposed);
        if (forge)
        {
            Assert.Equal(0, reader.ReadCalls);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
