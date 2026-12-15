namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Consumes actual native revision output and atomically rejects a missing Host-owned successor.</summary>
    [Theory]
    [MemberData(nameof(MappedRevisionCases))]
    public async Task ReplaceAsync_MappedRevision_UsesActualHostGeneratorAndRejectsUnchangedSuccessor(
        string target,
        bool generator
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, mapped: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        if (generator)
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """
                CREATE TRIGGER `VersionRevision` BEFORE UPDATE ON `VersionEdges` FOR EACH ROW
                SET NEW.`Revision` = UUID()
                """,
                cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(Key());

        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => edge
            .WithData(s_payload)
            .IfVersion(before)
            .ReplaceAsync("changed", cancellationToken));

        var value = await host
            .Set<VersionEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);

        // Assert
        if (generator)
        {
            Assert.Null(failure);
            Assert.Equal("changed", value);
            Assert.NotEqual(before.Export(), after.Export());
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(failure);
            Assert.Equal("before", value);
            Assert.Equal(before.Export(), after.Export());
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retains native opaque proof bytes even when the Host converter collapses two real revisions.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_LossyHostProofConverter_DoesNotNormalizeNativeTokenOrSuccessor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, mapped: true);
                model
                    .Entity<VersionEdge>()
                    .Property(row => row.Revision)
                    .HasConversion(
                        new ValueConverter<string, string>(
                            value => value.ToLowerInvariant(),
                            value => value.ToLowerInvariant()))
                    .UseCollation("utf8mb4_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "UPDATE `VersionEdges` SET `Revision` = 'REV-A'",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """
            CREATE TRIGGER `VersionRevision` BEFORE UPDATE ON `VersionEdges` FOR EACH ROW
            SET NEW.`Revision` = LOWER(OLD.`Revision`)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await writer
            .Edge(Key())
            .IfVersion(writer.ImportEdgeVersion(before.Export()))
            .WithData(s_payload)
            .ReplaceAsync("changed", cancellationToken);

        var after = await writer
            .Edge(Key())
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(Key())
            .IfVersion(before)
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var storedPayload = await host
            .Set<VersionEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var storedRevision = await host
            .Set<VersionEdge>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal("REV-A", Assert.IsType<string>(before.State.Version.Value));
        Assert.Equal("rev-a", Assert.IsType<string>(after.State.Version.Value));
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal("changed", storedPayload);
        Assert.Equal("rev-a", storedRevision);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
