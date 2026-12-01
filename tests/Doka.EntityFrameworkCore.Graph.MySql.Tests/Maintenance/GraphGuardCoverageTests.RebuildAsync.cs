namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Removing the actual target after validation cannot publish and preserves an earlier Host prefix.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RebuildAsync_LostTargetDuringPublication_RollsBackOnlyTheOwnedRebuild(
        string target,
        string layout,
        bool named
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

        var interference = new TargetInterference();
        await using var context = database.CreateContext(interceptor: interference);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        interference.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (named)
            {
                await context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
        });

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        var generations = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation`",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        Assert.True(interference.Invoked);
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(1L, prefix);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(rejection)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Coverage and active publication require actual full tuples after reported native success.</summary>
    [Theory]
    [MemberData(nameof(MetadataPublications))]
    public async Task RebuildAsync_SuppressedMetadataPublication_CannotClaimASuccessfulRebuild(
        string target,
        string layout,
        bool named,
        bool header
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

        var fault = new SuppressedDerivedWrite
        {
            Prefix = header
                ? "UPDATE `Maint_Scope` SET `ActiveGeneration`"
                : "UPDATE `Maint_Generation` SET `CoverageValidated`",
        };

        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (named)
            {
                await context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
            else
            {
                await context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);
            }
        });

        fault.Armed = false;
        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        var generations = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Generation`",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.True(fault.Invoked);
        Assert.Equal(0L, headers);
        Assert.Equal(0L, generations);
        Assert.Equal(1L, prefix);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(rejection)
                ?.Disposition);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
