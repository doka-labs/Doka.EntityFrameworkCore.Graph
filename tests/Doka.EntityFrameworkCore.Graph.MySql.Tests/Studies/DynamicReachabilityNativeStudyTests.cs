namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual Doka EF observations, own writes and Host rollback for each study strategy.</summary>
public sealed class DynamicReachabilityNativeStudyTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DynamicReachabilityNativeStudyTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses existing isolated native targets and all five explicitly named study strategies.</summary>
    public static TheoryData<string, int> Cases
    {
        get
        {
            var data = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                for (var strategy = 0; strategy < 5; strategy++)
                {
                    data.Add(targets[index].Alias, strategy);
                }
            }

            return data;
        }
    }

    /// <summary>Whole-view validation sees executed EF, SQL and Graph writers; rollback is Host-owned.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task BeginTransactionAsync_CurrentNativeView_DetectsOwnWritersAndRestartAfterRollback(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });

        for (var node = 1; node <= 8; node++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = node,
                    Enabled = true,
                });
        }

        context.AddRange(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 2,
                ToId = 3,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 4,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 4,
                ToId = 3,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var observations = new List<bool>();
        long[] forward;
        long[] reverse;
        var selected = (StudyReachabilityStrategy)strategy;

        // Act
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            var study = new NativeDynamicReachabilityStudy(context, selected);
            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 2)
                .ExecuteDeleteAsync(cancellationToken);

            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 4)
                .ExecuteDeleteAsync(cancellationToken);

            // WHY: The still-true cached answer is an actual unsafe integration control: neither
            // DbContext identity nor unchanged transaction identity proves freshness after own writes.
            observations.Add(study.Index.Reachable(1, 3));
            observations.Add(!await study.ReachableAsync(1, 3, cancellationToken));
            var graph = context
                .Graph<NativeDirectedGraph>()
                .InGraph(7L);

            await graph
                .Mutations()
                .AddEdgeAsync(4, 3, cancellationToken);

            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            forward = await study.ReachedAsync(1, false, cancellationToken);
            reverse = await study.ReachedAsync(3, true, cancellationToken);
            observations.Add(await study.ReachableAsync(8, 8, cancellationToken));
            _output.WriteLine(
                $"strategy={selected};seed={StudyReachabilityIndex.Seed};"
                + $"nativeValidations={study.Validations};validationRows={study.ValidationRows};"
                + $"refreshes={study.Refreshes};siUpdates={study.MutationUpdates};originalCopies=1;"
                + $"trees={study.Index.TreeCount};representatives={study.Index.RepresentativeCount};"
                + $"reachableEntries={study.Index.RetainedReachableEntries};"
                + $"parentEntries={study.Index.RetainedParentEntries};"
                + $"supportDecisions={study.Index.SupportDecisions};residual={study.Index.ResidualSearches}");

            await transaction.RollbackAsync(cancellationToken);
        }

        await using var restarted = database.CreateContext();
        await using var read =
            await restarted.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var reopened = new NativeDynamicReachabilityStudy(restarted, selected);
        observations.Add(await reopened.ReachableAsync(1, 3, cancellationToken));
        var originals = await restarted
            .Set<NativeEdge>()
            .Where(edge => edge.GraphId == 7)
            .CountAsync(cancellationToken);

        // Assert
        Assert.All(observations, Assert.True);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, forward);
        Assert.Equal(new long[] { 1, 3, 4 }, reverse);
        Assert.Equal(4, originals);
        Assert.Equal(1, reopened.Refreshes);
    }

    /// <summary>Canceled observation discards the previously validated derived index.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachableAsync_CanceledValidation_CannotReturnACachedAnswer(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        context.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        await study.ReachableAsync(1, 1, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var error = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, canceled.Token));
        var indexError = Record.Exception(() => { _ = study.Index; });

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.IsType<InvalidOperationException>(indexError);
    }

    /// <summary>Checks a second connection's commit against existing and renewed Host snapshots.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task BeginTransactionAsync_IndependentWriterCommit_RequiresCurrentViewRevalidation(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        setup.Add(new NativeGraphInstance { Id = 7 });
        setup.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            });

        await setup.SaveChangesAsync(cancellationToken);
        await using var reader = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(reader, (StudyReachabilityStrategy)strategy);
        bool before;
        bool sameSnapshot;
        bool newSnapshot;

        // Act
        await using (var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            before = await study.ReachableAsync(1, 2, cancellationToken);
            await using var writer = database.CreateContext();
            writer.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await writer.SaveChangesAsync(cancellationToken);
            sameSnapshot = await study.ReachableAsync(1, 2, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
        }

        await using (await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            newSnapshot = await study.ReachableAsync(1, 2, cancellationToken);
        }

        // Assert
        Assert.False(before);
        Assert.False(sameSnapshot);
        Assert.True(newSnapshot);
        Assert.Equal(1, study.Refreshes);
        Assert.Equal(1, study.MutationUpdates);
    }

    /// <summary>Uses native fallback for composed, filtered and paged consumers.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachedAsync_NativeCompositionFallback_PreservesFiltersPagesCountsAndBothDirections(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Structural();

        var forward = scope
            .ReachableFrom(1)
            .IncludingAnchor()
            .Select(node => node.Key)
            .OrderBy(key => key);

        var reverse = scope
            .ReachableTo(4)
            .IncludingAnchor()
            .Select(node => node.Key)
            .OrderBy(key => key);

        var composed = scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (node, reached) => node.Key == reached.Key)
            .Where(node => node.Key >= 3)
            .Select(node => node.Key)
            .OrderBy(key => key);

        // Act
        var candidateForward = await study.ReachedAsync(1, false, cancellationToken);
        var candidateReverse = await study.ReachedAsync(4, true, cancellationToken);
        var fallbackForward = await forward.ToListAsync(cancellationToken);
        var fallbackReverse = await reverse.ToListAsync(cancellationToken);
        var page = await composed.ToPageAsync(new GraphPageRequest.Offset(1, 2, true), cancellationToken);
        var empty = await composed.ToPageAsync(new GraphPageRequest.Offset(100, 2, true), cancellationToken);
        var count = await composed.LongCountAsync(cancellationToken);
        var restricted = await scope
            .WhereTraversalNodes(node => node.Key != 3)
            .ReachableFrom(1)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(candidateForward, fallbackForward);
        Assert.Equal(candidateReverse, fallbackReverse);
        Assert.Equal(new long[] { 4, 5 }, page.Items);
        Assert.Equal(3L, page.TotalCount);
        Assert.Equal(3L, count);
        Assert.Empty(empty.Items);
        Assert.Equal(3L, empty.TotalCount);
        Assert.Equal(new long[] { 2, 4 }, restricted);
        Assert.Contains(5L, candidateForward);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Checks exact group net deltas against study sets before and after the atomic operation.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_AtomicGroupDelta_MatchesInitialAndFinalStudyRelations(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(context, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var before = await PairsAsync(study, cancellationToken);
        List<(long Source, long Target)>? added = null;
        long removed = -1;

        // Act
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var changes = await effects.Reachability!.Added.ToListAsync(callbackCancellationToken);
                    added = changes
                        .Select(change => (change.Source.Key, change.Target.Key))
                        .Order()

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToList();

                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken);

        var after = await PairsAsync(study, cancellationToken);

        // Assert
        Assert.NotNull(added);
        Assert.Equal(
            after
                .Except(before)
                .Order(),
            added);

        Assert.Equal(
            before
                .Except(after)
                .LongCount(),
            removed);

        Assert.Equal(new[] { (1L, 3L), (2L, 3L) }, added);
    }

    /// <summary>Tracks actual Host saves and node lifecycle through renewed support input.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task Add_TrackedHostEndpointAndNode_ChangesUseActualSavedInput(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });

        for (var node = 1; node <= 4; node++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = node,
                    Enabled = true,
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var observations = new List<bool>();
        var edge = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
            Enabled = true,
        };

        // Act
        observations.Add(!await study.ReachableAsync(1, 2, cancellationToken));
        context.Add(edge);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(await study.ReachableAsync(1, 2, cancellationToken));
        edge.ToId = 3;
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(1, 2, cancellationToken));
        observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
        context.Remove(edge);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(1, 3, cancellationToken));
        var removed = await context
            .Set<NativeNode>()
            .SingleAsync(node => node.GraphId == 7 && node.Id == 2, cancellationToken);

        context.Remove(removed);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(2, 2, cancellationToken));
        observations.Add(await study.ReachableAsync(1, 1, cancellationToken));

        // Assert
        Assert.All(observations, Assert.True);
        Assert.Equal(2, study.Refreshes);
        Assert.Equal(4, study.MutationUpdates);
    }

    /// <summary>Actual Host instance end/reintroduction never turns missing required identity into false.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachableAsync_GraphAndNode_EndReintroductionRechecksActualRequiredInstance(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var study = new NativeDynamicReachabilityStudy(host, (StudyReachabilityStrategy)strategy);

        // Act
        var before = await study.ReachableAsync(1, 1, cancellationToken);
        await host
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await host
            .Set<NativeGraphInstance>()
            .Where(instance => instance.Id == 7)
            .ExecuteDeleteAsync(cancellationToken);

        var missing = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, cancellationToken));
        var invalidated = Record.Exception(() => { _ = study.Index; });
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveGraphHostChangesAsync(
            host.SaveChangesAsync,
            cancellationToken);

        var reintroduced = await study.ReachableAsync(1, 1, cancellationToken);

        // Assert
        Assert.True(before);
        Assert.IsType<InvalidOperationException>(missing);
        Assert.IsType<InvalidOperationException>(invalidated);
        Assert.True(reintroduced);
        Assert.Equal(2, study.Refreshes);
    }

    private static async Task<HashSet<(long Source, long Target)>> PairsAsync(
        NativeDynamicReachabilityStudy study,
        CancellationToken cancellationToken
    )
    {
        var result = new HashSet<(long Source, long Target)>();

        for (var source = 1L; source <= 3; source++)
        {
            var reached = await study.ReachedAsync(source, false, cancellationToken);

            foreach (var target in reached)
            {
                result.Add((source, target));
            }
        }

        return result;
    }
}
