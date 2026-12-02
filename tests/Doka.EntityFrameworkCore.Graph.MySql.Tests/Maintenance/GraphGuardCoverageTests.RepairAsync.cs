namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Validation finds actual corruption and rebuild repairs required retained state without changing originals.
    /// </summary>
    [Theory]
    [MemberData(nameof(Corruptions))]
    public async Task RepairAsync_CompleteInspection_FindsCorruptionAndRebuildRestoresEveryRequiredRelation(
        string target,
        string layout,
        bool named,
        string corruption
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
        await InitializeAsync(context, named, cancellationToken);
        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(MaintenanceFixture.NamedGraph)
                : typeof(MaintenanceFixture.SimpleGraph));

        await CorruptAsync(context, binding.Descriptor, named, corruption, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await RepairAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await RepairAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var originals = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintOriginals`",
            cancellationToken);

        var hostNodes = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes`",
            cancellationToken);

        var covered = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation` WHERE `S0` = 7 AND `CoverageValidated` = 1",
            cancellationToken);

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.Findings > 0);
        Assert.True(result.AfterValid);

        if (corruption is "missing-arc" or "coherent-directed" or "coherent-undirected" or "missing-original-map")
        {
            Assert.True(result.HasEdgeTarget);
        }

        if (corruption is "zero-isolate")
        {
            Assert.True(result.HasNodeTarget);
        }

        Assert.Equal(2L, covered);
        Assert.Equal(4L, originals);
        Assert.Equal(5L, hostNodes);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
