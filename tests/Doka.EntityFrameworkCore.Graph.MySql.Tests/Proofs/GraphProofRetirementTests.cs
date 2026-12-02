namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retires Host read proof owners that an instance end removes, and ends the instance afterwards.</summary>
public sealed class GraphProofRetirementTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphProofRetirementTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Ending the graph-owned instance that owns a Host read proof's version and incarnation deletes that owner; Graph
    /// correlates the owner before the deletion and ends the instance with its nodes and edges.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EndAsync_InstanceOwningTheProof_RetiresTheProofOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var instance = context
            .Graph<RetireGraph>()
            .InGraph(7L)
            .Mutations()
            .Instance;

        // Act
        var support = instance.InspectSupport(GraphInstanceMutationOperation.End);
        var failure = await Record.ExceptionAsync(() => instance.EndAsync(cancellationToken));

        // Assert
        Assert.True(
            support.Status is GraphSupportStatus.Supported or GraphSupportStatus.Conditional,
            support.Status + " " + string.Join(",", support.Requirements.Select(requirement => requirement.Code)));

        Assert.Null(failure);
        Assert.Equal(
            0,
            await context
                .Set<RetireInstance>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await context
                .Set<RetireNode>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await context
                .Set<RetireEdge>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Ending the instance inside a group with a reachability delta publishes an empty final relation: every pair
    /// reachable before the end is reported as removed and none as added, with and without a Host read proof.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExecuteAsync_ReachabilityDeltaAroundInstanceEnd_ReportsEveryPairRemoved(
        string target,
        bool proof
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, proof: proof);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<RetireGraph>()
            .InGraph(7L)
            .Mutations();

        List<(long Source, long Target)> removed = [];
        var added = -1L;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, callbackCancellationToken) => await group.Instance.EndAsync(callbackCancellationToken),
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects
                        .Reachability
                        .Removed

                        // WHY: The effect query projects through expression trees, which cannot contain tuple literals
                        // (CS8143).
                        // ReSharper disable once SimplifyTupleCreation
                        .Select(pair => new ValueTuple<long, long>(pair.Source.Key, pair.Target.Key))
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken));

        // Assert
        Assert.Null(failure);
        Assert.Equal(0L, added);
        Assert.Equal([(1L, 2L)], removed);
        Assert.Equal(
            0,
            await context
                .Set<RetireInstance>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Ending the instance inside a group that captures direct changes reports every removed original edge with its
    /// canonical endpoints, with and without a Host read proof.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExecuteAsync_DirectChangesAroundInstanceEnd_ReportsTheRemovedEdge(
        string target,
        bool proof
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, proof: proof);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<RetireGraph>()
            .InGraph(7L)
            .Mutations();

        List<(GraphDirectEdgeChangeKind Kind, long Source, long Target)> changes = [];

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) => await group.Instance.EndAsync(callbackCancellationToken),
                async (effects, callbackCancellationToken) => changes = await effects
                    .DirectEdges!

                    // WHY: The effect query projects through expression trees, which cannot contain tuple literals
                    // (CS8143).
                    // ReSharper disable once SimplifyTupleCreation
                    .Select(change => new ValueTuple<GraphDirectEdgeChangeKind, long, long>(
                        change.Kind,
                        change.Edge.Source,
                        change.Edge.Target))
                    .ToListAsync(callbackCancellationToken),
                cancellationToken));

        // Assert
        Assert.Null(failure);
        Assert.Equal([(GraphDirectEdgeChangeKind.Removed, 1L, 2L)], changes);
        Assert.Equal(
            0,
            await context
                .Set<RetireEdge>()
                .CountAsync(cancellationToken));
    }

    /// <summary>
    /// Ending a Host-owned instance through the Host callback that deletes the proof owner retires that owner and ends
    /// the instance.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EndUsingHostAsync_HostDeletesTheProofOwner_RetiresTheProofOwner(
        string target
    )
    {
        // Act
        var run = await EndUsingHostAsync(target, deleteOwner: true);

        // Assert
        Assert.Null(run.Failure);
        Assert.Equal(0, run.Instances);
    }

    /// <summary>
    /// A Host callback that leaves the proof-owning instance in place does not end it; the write is rejected and the
    /// instance, its nodes and its edges stay.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task EndUsingHostAsync_HostKeepsTheProofOwner_IsRejected(
        string target
    )
    {
        // Act
        var run = await EndUsingHostAsync(target, deleteOwner: false);

        // Assert
        Assert.Equal(
            "The lifecycle callback left an authoritative instance source participating.",
            Assert.IsType<GraphMutationRejectedException>(run.Failure)
                .Message);

        Assert.Equal(1, run.Instances);
        Assert.Equal(2, run.Nodes);
    }

    private async Task<EndRun> EndUsingHostAsync(
        string target,
        bool deleteOwner
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, graphOwned: false);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var failure = await Record.ExceptionAsync(() => context
            .Graph<RetireGraph>()
            .InGraph(7L)
            .Mutations()
            .Instance
            .EndUsingHostAsync(
                async callbackCancellationToken =>
                {
                    if (deleteOwner)
                    {
                        // WHY: EndUsingHostAsync awaits this callback before the captured context is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        await context.Database.ExecuteSqlRawAsync(
                            "DELETE FROM `RetireInstances` WHERE `Id` = 7",
                            callbackCancellationToken);
                    }
                },
                cancellationToken));

        return new EndRun(
            failure,
            await context
                .Set<RetireInstance>()
                .CountAsync(cancellationToken),
            await context
                .Set<RetireNode>()
                .CountAsync(cancellationToken));
    }

    public static TheoryData<string, bool> ProofCases()
    {
        var cases = new TheoryData<string, bool>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, true);
            cases.Add(target, false);
        }

        return cases;
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool graphOwned = true,
        bool proof = true
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, graphOwned, proof),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `RetireInstances` (`Id`,`Revision`,`Incarnation`) VALUES (7,'state-1',1)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `RetireNodes` (`GraphId`,`Id`) VALUES (7,1),(7,2)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `RetireEdges` (`GraphId`,`FromId`,`ToId`) VALUES (7,1,2)",
            cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model,
        bool graphOwned,
        bool proof
    )
    {
        model
            .Entity<RetireInstance>()
            .ToTable("RetireInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RetireInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RetireInstance>()
            .Property(row => row.Revision)
            .HasMaxLength(64);

        model
            .Entity<RetireNode>()
            .ToTable("RetireNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<RetireEdge>()
            .ToTable("RetireEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });

        model.HasGraph<RetireGraph>(graph =>
        {
            graph
                .HasIdentity("proof.retirement")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<RetireInstance>(instance =>
            {
                instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation);

                if (graphOwned)
                {
                    instance.GraphOwned();
                }
            });

            graph.Nodes<RetireNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<RetireEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            if (proof)
            {
                graph.HasHostReadProof<long>(
                    "retire",
                    declaration => declaration
                        .FromInstance<RetireInstance>()
                        .Nodes<RetireNode>()
                        .Edges<RetireEdge>());
            }
        });
    }

    private sealed record EndRun(
        Exception? Failure,
        int Instances,
        int Nodes
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetireGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetireInstance
    {
        public long Id { get; set; }
        public string Revision { get; set; } = string.Empty;
        public long Incarnation { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetireNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetireEdge
    {
        public long GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
    }
}
