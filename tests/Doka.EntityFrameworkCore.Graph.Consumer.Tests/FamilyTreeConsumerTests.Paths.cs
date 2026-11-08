namespace Doka.Graph.Consumer.Tests;

public sealed partial class FamilyTreeConsumerTests
{
    /// <summary>Uses every public exact/explorative structural path terminal on the same family input.</summary>
    public static TheoryData<string, PathQueryOperation> PathOperations
    {
        get
        {
            var cases = new TheoryData<string, PathQueryOperation>();
            var targets = MariaDbTarget.Selected();

            // WHY: Read the selected target list by index while expanding each target into its operation cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var operation in new[]
                    {
                        PathQueryOperation.Find,
                        PathQueryOperation.Shortest,
                        PathQueryOperation.ExploreFind,
                        PathQueryOperation.ExploreShortest,
                    })
                {
                    cases.Add(targets[index].Alias, operation);
                }
            }

            return cases;
        }
    }

    /// <summary>Pair terminals prove forward reachability and distinguish the reverse directed answer.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PublicPairReachabilityTerminalsPreserveDirectionAndExplicitProof(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = Scope(host);

        // Act
        var direct = await graph.CanReachAsync(
            FamilyTreeConsumerScenario.Grandparent,
            FamilyTreeConsumerScenario.Child,
            cancellationToken);

        var exact = await graph
            .ReachabilityBetween(
                FamilyTreeConsumerScenario.Grandparent,
                FamilyTreeConsumerScenario.Child)
            .ExecuteAsync(cancellationToken);

        var exploration = await graph
            .ReachabilityBetween(
                FamilyTreeConsumerScenario.Grandparent,
                FamilyTreeConsumerScenario.Child)
            .ExploreAsync(cancellationToken);

        var reverse = await graph.CanReachAsync(
            FamilyTreeConsumerScenario.Child,
            FamilyTreeConsumerScenario.Grandparent,
            cancellationToken);

        // Assert
        Assert.True(direct);
        Assert.True(exact);
        Assert.True(exploration.IsComplete);
        Assert.True(exploration.IsReachable);
        Assert.False(reverse);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>All public structural path terminals return stable original-edge witnesses for the diamond.</summary>
    [Theory]
    [MemberData(nameof(PathOperations))]
    public async Task PublicExactAndExplorativePathsPreserveOriginalWitnesses(
        string target,
        PathQueryOperation operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = Scope(host)
            .PathsBetween(FamilyTreeConsumerScenario.Grandparent, FamilyTreeConsumerScenario.Child);

        GraphPathExploration<Guid, Guid, SimpleEdgeKey<Guid>>? exploration = null;

        // Act
        GraphPathResult<Guid, Guid, SimpleEdgeKey<Guid>>? result;

        switch (operation)
        {
            case PathQueryOperation.Find:
                result = await query.FindAsync(cancellationToken);
                break;
            case PathQueryOperation.Shortest:
                result = await query.ShortestAsync(cancellationToken);
                break;
            case PathQueryOperation.ExploreFind:
                exploration = await query.ExploreFindAsync(cancellationToken);
                result = exploration.Result;
                break;
            case PathQueryOperation.ExploreShortest:
                exploration = await query.ExploreShortestAsync(cancellationToken);
                result = exploration.Result;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }

        // Assert
        var proved = Assert.IsType<GraphPathResult<Guid, Guid, SimpleEdgeKey<Guid>>>(result);
        Assert.Equal(GraphPathOutcome.Found, proved.Outcome);

        if (exploration is not null)
        {
            Assert.True(exploration.IsComplete);
        }

        var path = Assert.IsType<GraphPath<Guid, Guid, SimpleEdgeKey<Guid>>>(proved.Path);
        Assert.Equal(2, path.Count);
        Assert.Equal(FamilyTreeConsumerScenario.Grandparent, path.Start.Key);
        Assert.Equal(FamilyTreeConsumerScenario.Child, path.End.Key);
        Assert.Equal(path[0].To.Key, path[1].From.Key);
        Assert.Contains(
            path[0].To.Key,
            new[] { FamilyTreeConsumerScenario.FirstParent, FamilyTreeConsumerScenario.SecondParent });

        Assert.All(
            path,
            step =>
            {
                Assert.Equal(FamilyTreeConsumerScenario.FamilyId, step.Edge.Graph.Key);
                Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
                Assert.False(step.IsReversed);
                Assert.Equal(step.From.Key, step.Edge.Key.First);
                Assert.Equal(step.To.Key, step.Edge.Key.Second);
            });

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A proved reverse absence differs from an existing isolate's zero-edge reflexive path.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PublicPathsDistinguishNoRouteAndAZeroEdgeReflexiveResult(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = Scope(host);

        // Act
        var absent = await graph
            .PathsBetween(
                FamilyTreeConsumerScenario.Child,
                FamilyTreeConsumerScenario.Grandparent)
            .FindAsync(cancellationToken);

        var reflexive = await graph
            .PathsBetween(
                FamilyTreeConsumerScenario.Isolated,
                FamilyTreeConsumerScenario.Isolated)
            .ShortestAsync(cancellationToken);

        var reachable = await graph.CanReachAsync(
            FamilyTreeConsumerScenario.Isolated,
            FamilyTreeConsumerScenario.Isolated,
            cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.NoRoute, absent.Outcome);
        Assert.Null(absent.Path);
        Assert.Equal(GraphPathOutcome.Found, reflexive.Outcome);
        var path = Assert.IsType<GraphPath<Guid, Guid, SimpleEdgeKey<Guid>>>(reflexive.Path);
        Assert.Empty(path);
        Assert.Equal(FamilyTreeConsumerScenario.Isolated, path.Start.Key);
        Assert.Equal(path.Start, path.End);
        Assert.True(reachable);
    }

    /// <summary>Exact and exploratory path requests both retain the missing required target error.</summary>
    [Theory]
    [MemberData(nameof(PathOperations))]
    public async Task PublicPathTerminalsPreserveRequiredMissingTargetFailure(
        string target,
        PathQueryOperation operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = Scope(host)
            .PathsBetween(
                FamilyTreeConsumerScenario.Grandparent,
                FamilyTreeConsumerScenario.Missing);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            switch (operation)
            {
                case PathQueryOperation.Find:
                    _ = await query.FindAsync(cancellationToken);
                    break;
                case PathQueryOperation.Shortest:
                    _ = await query.ShortestAsync(cancellationToken);
                    break;
                case PathQueryOperation.ExploreFind:
                    _ = await query.ExploreFindAsync(cancellationToken);
                    break;
                case PathQueryOperation.ExploreShortest:
                    _ = await query.ExploreShortestAsync(cancellationToken);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>An explicit exploratory budget stop retains undecided state rather than claiming NoRoute.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PublicPathExplorationRetainsAnUndecidedTransitionStop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = Scope(host)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 })
            .PathsBetween(FamilyTreeConsumerScenario.Grandparent, FamilyTreeConsumerScenario.Child);

        // Act
        var result = await query.ExploreShortestAsync(cancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Null(result.Result);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
    }

    /// <summary>Adding the same complete parent relation twice preserves simple-edge idempotence.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PublicParentageAdditionIsIdempotentAndUsesTheStructuralKey(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var service = new FamilyTreeService(host);

        var participants = await Scope(host)
            .Nodes
            .Where(person => person.Key == FamilyTreeConsumerScenario.Isolated
                || person.Key == FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        var parent = participants.Single(person => person.Key == FamilyTreeConsumerScenario.Isolated);
        var child = participants.Single(person => person.Key == FamilyTreeConsumerScenario.Child);

        // Act
        var added = await service.AddParentageAsync(FamilyTreeConsumerScenario.FamilyId,
            parent,
            child,
            cancellationToken);

        var repeated = await service.AddParentageAsync(
            FamilyTreeConsumerScenario.FamilyId,
            FamilyTreeConsumerScenario.Isolated,
            FamilyTreeConsumerScenario.Child,
            cancellationToken);

        var parents = await service
            .ParentsOf(FamilyTreeConsumerScenario.FamilyId, FamilyTreeConsumerScenario.Child)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(added.Edge.Key, repeated.Edge.Key);
        Assert.Equal(3, parents.Count);
        Assert.Contains(parents, candidateParent => candidateParent.Key == FamilyTreeConsumerScenario.Isolated);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
