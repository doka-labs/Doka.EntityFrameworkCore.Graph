namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies actual participation, Host callbacks and instance lifecycle against native rows.</summary>
public sealed class GraphNodeLifecycleTests
{
    private static readonly GraphData<NodeValues> s_data = new("lifecycle.node");
    private static readonly GraphData<NodePatch> s_patch = new("lifecycle.patch");
    private static readonly GraphData<bool> s_enabled = new("lifecycle.enabled");
    private readonly GraphDatabaseFixture _fixture;

    public GraphNodeLifecycleTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets ordinary and retained compact-adjacency execution profiles.</summary>
    public static TheoryData<string, bool> Layouts => GraphHostProofSaveTests.Compositions;

    /// <summary>Gets bounded low and high degrees for native command-growth verification.</summary>
    public static TheoryData<string, int> Degrees
    {
        get
        {
            var data = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 8);
                data.Add(target.Alias, 64);
            }

            return data;
        }
    }

    /// <summary>Preserves a filtered compact source's physical shape between planning and final capture.</summary>
    [Fact]
    public void GetService_FilteredCompactNodeShape_SurvivesIndexPlanningAndFinalModelCapture()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=offline_lifecycle;User ID=offline",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        using var context = new NativeContext(options) { Configuration = model => Configure(model, false, true) };

        // Act
        var runtime = context.Model;
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var actual = GraphModelMapping.Get(runtime, typeof(LifecycleGraph));
        var declared = GraphModelMapping.Get(design, typeof(LifecycleGraph));

        // Assert
        Assert.NotNull(actual.Adjacency);
        Assert.Equal(declared.StorageShape, actual.StorageShape);
        Assert.NotEmpty(actual.Adjacency!.Tables);
        Assert.Contains(actual.Adjacency.Tables, table => table.Role is GraphAdjacencyTableRole.CompactNode);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>Creates isolated nodes from typed mapped values and checks idempotent data claims.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task AddNodeAsync_TypedIsolatedNodeCreation_PreservesClaimsAndRetainedGenerations(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
            await graph.RebuildAsync(cancellationToken);
        }

        var writer = graph.Mutations();

        // Act
        var added = await writer.AddNodeAsync(4L, s_data, new NodeValues("isolated"), cancellationToken);
        var repeated = await writer
            .Node(4L)
            .WithData(s_data)
            .EnsureAsync(new NodeValues("isolated"), cancellationToken);

        var conflict = await Record.ExceptionAsync(() => writer
            .Node(4L)
            .WithData(s_data)
            .EnsureAsync(new NodeValues("different"), cancellationToken));

        var actual = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 4)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var maps = adjacency
            ? await MaintenanceFixture.ScalarAsync(
                host,
                "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 4",
                cancellationToken)
            : 0;

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(4L, added.Node.Key);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(
            GraphMutationRejectionReason.DataConflict,
            Assert.IsType<GraphMutationRejectedException>(conflict)
                .Reason);

        Assert.Equal("isolated", actual);
        Assert.Equal(
            adjacency
                ? 2
                : 0,
            maps);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Genuine node births do not authorize repairing missing coverage for an existing node.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddUsingHostAsync_ExistingNodeCallback_CannotRepairAMissingValidatedCompactMap(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync("DELETE FROM `Life_CompactNode` WHERE `N0` = 1", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .AddUsingHostAsync(_ => Task.CompletedTask, cancellationToken));

        var maps = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 1",
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0, maps);
        Assert.Equal(
            3,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Does not require a hypothetical original-edge mapping to mutate isolated node participation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNodeAsync_NodeOnlyDefinition_SupportsIsolatedNodesAndEmptyEdgeClear(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, false, false);
                model.HasGraph<NodeOnlyGraph>(graph =>
                {
                    graph
                        .HasIdentity("lifecycle.node-only")
                        .IsDirected();

                    graph.Instances<NativeGraphInstance>(source => source.HasGraphKey(row => row.Id));
                    graph.Nodes<NativeNode>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .HasData(s_data, data => data.Map(value => value.Payload, row => row.Payload)));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = host
            .Graph<NodeOnlyGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var added = await writer.AddNodeAsync(4L, s_data, new NodeValues("isolated"), cancellationToken);
        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var removed = await writer
            .Node(4L)
            .RemoveAsync(cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(0L, cleared.Removed);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(3, nodes);
        Assert.Equal(
            1,
            await host
                .Set<NativeGraphInstance>()
                .CountAsync(cancellationToken));
    }

    /// <summary>Keeps typed omission distinct from explicit null and checks actual unchanged updates.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReplaceAsync_NodeData_ChangesPreserveOptionalPresenceAndActualNoopReceipts(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var node = graph
            .Mutations()
            .Node(1L);

        // Act
        var omitted = await node
            .WithData(s_patch)
            .ReplaceAsync(new NodePatch(GraphValue.Omitted<string?>()), cancellationToken);

        var cleared = await node
            .WithData(s_patch)
            .ReplaceAsync(
                new NodePatch(GraphValue.Specified<string?>(null)),
                cancellationToken);

        var actualNull = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var optional = await node
            .WithData(s_patch)
            .UpdateAsync(
                change => change.Set(
                    value => value.Payload,
                    GraphValue.Specified<string?>("optional")),
                cancellationToken);

        var omittedUpdate = await node
            .WithData(s_patch)
            .UpdateAsync(
                change => change.Set(
                    value => value.Payload,
                    GraphValue.Omitted<string?>()),
                cancellationToken);

        var changed = await node
            .WithData(s_data)
            .UpdateAsync(
                change => change.Set(value => value.Payload, "updated"),
                cancellationToken);

        var repeated = await node
            .WithData(s_data)
            .ReplaceAsync(new NodeValues("updated"), cancellationToken);

        var actual = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, omitted.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, cleared.Outcome);
        Assert.Null(actualNull);
        Assert.Equal(GraphChangeOutcome.Changed, optional.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, omittedUpdate.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, repeated.Outcome);
        Assert.Equal("updated", actual);
        Assert.Equal(
            3,
            await host
                .Set<NativeEdge>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Prevents a node data update from silently detaching surviving incident originals.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReplaceAsync_NodeDataWithdrawalWithIncidentOriginals_RollsBackActualUpdate(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .WithData(s_enabled)
            .ReplaceAsync(false, cancellationToken));

        var enabled = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(enabled);
        Assert.Equal(3, edges);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rejects Restrict before effects, then removes actual incident originals and participation.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveAsync_RestrictAnd_DetachHaveDistinctAtomicNativeEffects(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
            await graph.RebuildAsync(cancellationToken);
        }

        var node = graph
            .Mutations()
            .Node(1L);

        // Act
        var restricted = await Record.ExceptionAsync(() => node.RemoveAsync(cancellationToken));
        var countBefore = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var receipt = await node.DetachAsync(cancellationToken);
        var nodes = await host
            .Set<NativeNode>()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.FromId,
                row.ToId,
            })
            .ToArrayAsync(cancellationToken);

        var maps = adjacency
            ? await MaintenanceFixture.ScalarAsync(
                host,
                "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 1",
                cancellationToken)
            : 0;

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(restricted)
                .Reason);

        Assert.Equal(3, countBefore);
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal([2L, 3L], nodes);
        var remaining = Assert.Single(edges);
        Assert.Equal(2L, remaining.FromId);
        Assert.Equal(3L, remaining.ToId);
        Assert.Equal(0, maps);
        Assert.Equal(
            1,
            await host
                .Set<NativeGraphInstance>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Restores the complete participation and original prefix after a real incident delete failed.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DetachAsync_DetachFailureAfterActualFirstDelete_RestoresAllRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            await SeedAsync(setup, cancellationToken);
            await SeedEdgesAsync(setup, cancellationToken);
        }

        var expected = new InvalidOperationException("Injected after the first genuine incident-original delete.");
        var interceptor = new FailIncidentDelete(expected);
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .DetachAsync(cancellationToken));

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edgeCount = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, interceptor.ActualEffects);
        Assert.Equal(3, nodeCount);
        Assert.Equal(3, edgeCount);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Bounds native command growth by actual originals rather than pairwise duplicate comparisons.</summary>
    [Theory]
    [MemberData(nameof(Degrees))]
    public async Task DetachAsync_IncidentDeduplication_UsesLinearNativeCommands(
        string target,
        int degree
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);

        for (var index = 0; index < degree; index++)
        {
            var id = index + 10;
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (7,{id},0,1)",
                cancellationToken);

            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,1,{id},0,1)",
                cancellationToken);
        }

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var before = database.Probe.Commands.Count;

        // Act
        var removed = await host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .DetachAsync(cancellationToken);

        var commands = database.Probe.Commands.Count - before;
        var remaining = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(0, remaining);
        Assert.True(
            commands <= degree * 24 + 256,
            "Native lifecycle commands exceeded the fixed setup plus linear per-original envelope: " + commands);

        Assert.Equal(
            degree + 2,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves nodes and the usable owner on clear, then explicitly ends the graph-owned owner.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ClearEdgesAsync_Clear_PreservesNodesAndInstanceWhileEndRetiresTheActualOwner(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var writer = graph.Mutations();

        // Act
        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var nodesAfterClear = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var ownersAfterClear = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        var ended = await writer.Instance.EndAsync(cancellationToken);
        var next = await Record.ExceptionAsync(() => writer
            .Node(2L)
            .EnsureAsync(cancellationToken));

        var ownerCount = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, cleared.Removed);
        Assert.Equal(3, nodesAfterClear);
        Assert.Equal(1, ownersAfterClear);
        Assert.Equal(7L, ended.Graph.Key);
        Assert.IsType<GraphException>(next, exactMatch: false);
        Assert.Equal(0, ownerCount);
        Assert.Equal(
            0,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await host
                .Set<NativeEdge>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Runs actual Host persistence and rejects a successful callback that leaves the wrong state.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveAsync_HostPopulation_RequiresCallbackAndVerifiesActualSavedState(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var writer = graph.Mutations();
        var calls = 0;
        var saved = 0;
        var observedCancellationToken = CancellationToken.None;

        // Act
        var implicitDelete = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveAsync(cancellationToken));

        var falseSuccess = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveUsingHostAsync(
                _ =>
                    Task.CompletedTask,
                cancellationToken));

        var added = await writer
            .Node(4L)
            .AddUsingHostAsync(
                async signalCancellationToken =>
                {
                    observedCancellationToken = signalCancellationToken;
                    calls++;
                    host.Add(
                        new NativeNode
                        {
                            GraphId = 7,
                            Id = 4,
                            Enabled = true,
                        });

                    saved = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken);

        var entity = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 4, cancellationToken);

        var removed = await writer
            .Node(4L)
            .RemoveUsingHostAsync(
                async signalCancellationToken =>
                {
                    calls++;
                    host.Remove(entity);
                    await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.HostLifecycleRequired,
            Assert.IsType<GraphMutationRejectedException>(implicitDelete)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(falseSuccess)
                .Reason);

        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(2, calls);
        Assert.Equal(cancellationToken, observedCancellationToken);
        Assert.Equal(1, saved);
        Assert.Equal(
            3,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A node callback cannot return success after silently ending its addressed graph context.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveUsingHostAsync_NodeCallback_MustPreserveTheActualInstanceLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        var owner = await host
            .Set<NativeGraphInstance>()
            .SingleAsync(cancellationToken);

        var node = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .RemoveUsingHostAsync(
                async signalCancellationToken =>
                {
                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.Remove(node);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host
                        .Entry(owner)
                        .Property("Alive")
                        .CurrentValue = false;

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken));

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(row => EF.Property<bool>(row, "Alive"), cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphException>(failure, exactMatch: false);
        Assert.Equal(1, owners);
        Assert.Equal(3, nodes);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Shares actual Host save, node birth and a dependent edge with the enclosing atomic group.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_NestedNodeHostCallbackAndEdge_ShareOneOuterRollback(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var expected = new InvalidOperationException("The enclosing Host graph unit failed after its child effects.");
        var observed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                await host.SaveGraphHostChangesAsync(

                                    // ReSharper disable once AccessToDisposedClosure
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);

                    await writer.AddEdgeAsync(1L, 4L, signalCancellationToken);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    observed = await host
                        .Set<NativeEdge>()
                        .CountAsync(signalCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, observed);
        Assert.Equal(3, nodes);
        Assert.Equal(0, edges);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Ends the Host instance while retaining Host node resources and the outer transaction.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EndUsingHostAsync_EndUsingHost_CoordinatesActualOwnerWithdrawalAndPreservesHostNodes(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        var owner = await host
            .Set<NativeGraphInstance>()
            .SingleAsync(cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var callbackCount = 0;

        // Act
        var receipt = await graph
            .Mutations()
            .Instance
            .EndUsingHostAsync(
                async signalCancellationToken =>
                {
                    callbackCount++;
                    host
                        .Entry(owner)
                        .Property("Alive")
                        .CurrentValue = false;

                    await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken);

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(row => EF.Property<bool>(row, "Alive"), cancellationToken);

        var resources = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(7L, receipt.Graph.Key);
        Assert.Equal(1, callbackCount);
        Assert.Equal(0, owners);
        Assert.Equal(
            1,
            await host
                .Set<NativeGraphInstance>()
                .CountAsync(cancellationToken));

        Assert.Equal(3, resources);
        Assert.Equal(0, edges);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Restores preceding native graph effects when an awaited Host callback throws.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task DetachUsingHostAsync_HostCallbackFailure_RollsBackActualIncidentDeletes(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var expected = new InvalidOperationException("The explicit Host lifecycle callback failed.");
        var observedRemovedEdges = -1;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .DetachUsingHostAsync(
                async signalCancellationToken =>
                {
                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    observedRemovedEdges = await host
                        .Set<NativeEdge>()
                        .CountAsync(signalCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, observedRemovedEdges);
        Assert.Equal(3, nodes);
        Assert.Equal(3, edges);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rejects a claimed instance end whose callback leaves the authoritative owner valid.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EndUsingHostAsync_EndUsingHost_RequiresActualInstanceSourceWithdrawal(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Instance
            .EndUsingHostAsync(_ => Task.CompletedTask, cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3, nodes);
        Assert.Equal(3, edges);
        Assert.Equal(1, owners);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A constant fixed-instance key grants no permission to manufacture an ended lifetime.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EndAsync_FixedInstanceWithoutLifetimeOwner_RejectsEndBeforeEffects(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, false, false);
                model.HasGraph<FixedGraph>(graph =>
                {
                    graph
                        .HasIdentity("lifecycle.fixed")
                        .IsDirected()
                        .FixedInstance(7L);

                    graph.Nodes<NativeNode>(node => node.HasNodeKey(row => row.Id));
                    graph.Edges<NativeEdge>(edge => edge
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<FixedGraph>()
            .InGraph(7L)
            .Mutations()
            .Instance
            .EndAsync(cancellationToken));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(3, edges);
        Assert.Equal(
            3,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await host
                .Set<NativeGraphInstance>()
                .CountAsync(cancellationToken));
    }

    private static void Configure(
        ModelBuilder model,
        bool hostPopulation,
        bool adjacency
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeGraphInstance>()
            .Property<bool>("Alive")
            .HasDefaultValue(true);

        model
            .Entity<NativeNode>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeNode>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeEdge>()
            .Property(row => row.TenantId)
            .HasDefaultValue(0L);

        model.HasGraph<LifecycleGraph>(graph =>
        {
            graph
                .HasIdentity("node.lifecycle")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance
                .HasGraphKey(row => row.Id)
                .WhereSource(row => EF.Property<bool>(row, "Alive"))
                .GraphOwned());

            if (hostPopulation)
            {
                graph.HostNodes<NativeNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));
            }
            else
            {
                graph.Nodes<NativeNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Enabled)
                    .HasData(s_data, data => data.Map(value => value.Payload, row => row.Payload))
                    .HasData(s_patch, data => data.MapOptional(value => value.Payload, row => row.Payload))
                    .HasData(s_enabled, data => data.Map(value => value, row => row.Enabled)));
            }

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            if (adjacency)
            {
                graph.Adjacency(storage => storage
                    .ToTables("Life_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            }
        });
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`,`Payload`)
            VALUES (101,7,1,0,1,'one'),(102,7,2,0,1,'two'),(103,7,3,0,1,'three')
            """,
            cancellationToken);
    }

    private static Task<int> SeedEdgesAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`)
        VALUES (7,1,2,0,1),(7,3,1,0,1),(7,2,3,0,1)
        """,
        cancellationToken);

    private sealed class NodeValues
    {
        public NodeValues(
            string? payload
        )
        {
            Payload = payload;
        }

        public string? Payload { get; }
    }

    private sealed record NodePatch(GraphValue<string?> Payload);

    /// <summary>Declares explicit participation and graph-owned instance lifecycle for native controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LifecycleGraph : GraphAccess<long, long>;

    /// <summary>Declares a constant source context with no separately owned lifecycle authority.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedGraph : GraphAccess<long, long>;

    /// <summary>Declares node participation without selecting any original-edge source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeOnlyGraph : GraphAccess<long, long>;

    private sealed class FailIncidentDelete : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FailIncidentDelete(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int ActualEffects { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal))
            {
                ActualEffects++;

                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
