namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphScalabilityTests
{
    /// <summary>A Host-supplied reader cannot certify the native named-original index.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task LongCountAsync_NamedOriginalIndex_RequiresTheGenuineCatalogReader(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency: true);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var interceptor = new SuppressedIndexInventory();
        await using var host = database.CreateContext(interceptor: interceptor);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(host, 2, postgres: false, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        interceptor.Enabled = true;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .IncomingNeighborsOf(3L)
            .LongCountAsync(cancellationToken));

        // Assert
        Assert.True(interceptor.Observed);
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Explains first and continued source batches while their actual frontier still exists.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(ExplainCases))]
    public async Task LongCountAsync_NeighborScan_ReportsNativeFirstAndContinuedBatchPlans(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var capture = false;
        var explain = NativeSourceExplainObserver.Create(command =>
        {
            // WHY: The observer deliberately reads the gate changed around the measured operation, not a frozen copy.
            // ReSharper disable once AccessToModifiedClosure
            if (!capture
                || !command
                    .CommandText
                    .TrimStart()
                    .StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
                || !command.CommandText.Contains("`ScaleEdges`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`ScaleNodes`", StringComparison.Ordinal)
                || !command.CommandText.Contains("`Sequence`", StringComparison.Ordinal))
            {
                return null;
            }

            for (var index = 0; index < command.Parameters.Count; index++)
            {
                if (command.Parameters[index].Value is long and > 128)
                {
                    return "neighbor-continued";
                }
            }

            return "neighbor-first";
        });

        await using var host = database.CreateContext(interceptor: explain);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(host, 10_000, postgres: false, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        if (adjacency)
        {
            await graph
                .Maintenance()
                .RebuildAsync(cancellationToken);
        }

        capture = true;

        // Act
        long count;

        try
        {
            count = await graph
                .IncomingNeighborsOf(5L)
                .LongCountAsync(cancellationToken);
        }
        catch
        {
            EmitPlans();

            throw;
        }

        var plans = explain.Diagnostics;
        EmitPlans();

        // Assert
        Assert.Equal(9_998L, count);
        Assert.Equal(
            s_expectedStringNeighborContinuedNeighborFirst,
            plans
                .Select(plan => plan.Shape)
                .OrderBy(shape => shape, StringComparer.Ordinal));

        Assert.All(
            plans,
            plan =>
            {
                Assert.NotNull(plan.Json);
                Assert.Null(plan.NativeError);
                Assert.Null(plan.DiagnosticError);

                if (adjacency)
                {
                    Assert.Matches(@"SELECT COUNT\(\*\)\s+FROM \(\s+SELECT", plan.Sql);
                    Assert.Matches(@"SELECT COUNT\(\*\)\s+FROM `ScaleAdjMultiOwner`", plan.Sql);
                    Assert.Contains(
                        "FROM `ScaleAdjMultiArc` FORCE INDEX (`PRIMARY`)",
                        plan.Sql,
                        StringComparison.Ordinal);
                }
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);

        void EmitPlans()
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_PLAN "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = adjacency
                                ? "adjacency"
                                : "direct",
                            Edges = 10_000,
                            Plans = explain.Diagnostics,
                            MeasurementBoundary = "dedicated diagnostic rerun; "
                                + "EXPLAIN commands are absent from measured workloads",
                        }));
            }
            catch (Exception)
            {
                // WHY: Diagnostic output must never replace the original native execution failure.
            }
        }
    }
}
