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
    public async Task CurrentNativeViewDetectsOwnWritersAndRestartAfterRollback(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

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

        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
        var observations = new List<bool>();
        long[] forward;
        long[] reverse;
        var selected = (StudyReachabilityStrategy)strategy;

        // Act
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token))
        {
            var study = new NativeDynamicReachabilityStudy(context, selected);
            observations.Add(await study.ReachableAsync(1, 3, token));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 2)
                .ExecuteDeleteAsync(token);

            observations.Add(await study.ReachableAsync(1, 3, token));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 4)
                .ExecuteDeleteAsync(token);

            // WHY: The still-true cached answer is an actual unsafe integration control: neither
            // DbContext identity nor unchanged transaction identity proves freshness after own writes.
            observations.Add(study.Index.Reachable(1, 3));
            observations.Add(!await study.ReachableAsync(1, 3, token));
            var graph = context
                .Graph<NativeDirectedGraph>()
                .InGraph(7L);

            await graph
                .Mutations()
                .AddEdgeAsync(4, 3, token);

            observations.Add(await study.ReachableAsync(1, 3, token));
            forward = await study.ReachedAsync(1, false, token);
            reverse = await study.ReachedAsync(3, true, token);
            observations.Add(await study.ReachableAsync(8, 8, token));
            _output.WriteLine(
                $"strategy={selected};seed={StudyReachabilityIndex.Seed};"
                + $"nativeValidations={study.Validations};validationRows={study.ValidationRows};"
                + $"refreshes={study.Refreshes};siUpdates={study.MutationUpdates};originalCopies=1;"
                + $"trees={study.Index.TreeCount};representatives={study.Index.RepresentativeCount};"
                + $"reachableEntries={study.Index.RetainedReachableEntries};"
                + $"parentEntries={study.Index.RetainedParentEntries};"
                + $"supportDecisions={study.Index.SupportDecisions};residual={study.Index.ResidualSearches}");

            await transaction.RollbackAsync(token);
        }

        await using var restarted = database.CreateContext();
        await using var read = await restarted.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var reopened = new NativeDynamicReachabilityStudy(restarted, selected);
        observations.Add(await reopened.ReachableAsync(1, 3, token));
        var originals = await restarted
            .Set<NativeEdge>()
            .Where(edge => edge.GraphId == 7)
            .CountAsync(token);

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
    public async Task CanceledValidationCannotReturnACachedAnswer(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        context.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await context.SaveChangesAsync(token);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        await study.ReachableAsync(1, 1, token);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        // Act
        var error = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, canceled.Token));
        var indexError = Record.Exception(() => { _ = study.Index; });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.IsType<InvalidOperationException>(indexError);
    }

    /// <summary>Checks a second connection's commit against existing and renewed Host snapshots.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task IndependentWriterCommitRequiresCurrentViewRevalidation(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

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

        await setup.SaveChangesAsync(token);
        await using var reader = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(reader, (StudyReachabilityStrategy)strategy);
        bool before;
        bool sameSnapshot;
        bool newSnapshot;

        // Act
        await using (var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token))
        {
            before = await study.ReachableAsync(1, 2, token);
            await using var writer = database.CreateContext();
            writer.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await writer.SaveChangesAsync(token);
            sameSnapshot = await study.ReachableAsync(1, 2, token);
            await transaction.RollbackAsync(token);
        }

        await using (var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token))
        {
            newSnapshot = await study.ReachableAsync(1, 2, token);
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
    public async Task NativeCompositionFallbackPreservesFiltersPagesCountsAndBothDirections(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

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
        var candidateForward = await study.ReachedAsync(1, false, token);
        var candidateReverse = await study.ReachedAsync(4, true, token);
        var fallbackForward = await forward.ToListAsync(token);
        var fallbackReverse = await reverse.ToListAsync(token);
        var page = await composed.ToPageAsync(new GraphPageRequest.Offset(1, 2, true), token);
        var empty = await composed.ToPageAsync(new GraphPageRequest.Offset(100, 2, true), token);
        var count = await composed.LongCountAsync(token);
        var restricted = await scope
            .WhereTraversalNodes(node => node.Key != 3)
            .ReachableFrom(1)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(token);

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
    public async Task AtomicGroupDeltaMatchesInitialAndFinalStudyRelations(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var context = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(context, token);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(context, token);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var before = await PairsAsync(study, token);
        List<(long Source, long Target)>? added = null;
        long removed = -1;

        // Act
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, cancellation) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(cancellation);

                    await children.AddEdgeAsync(1L, 2L, cancellation);
                    await children.AddEdgeAsync(2L, 3L, cancellation);
                },
                async (effects, cancellation) =>
                {
                    var changes = await effects.Reachability!.Added.ToListAsync(cancellation);
                    added = changes
                        .Select(change => (change.Source.Key, change.Target.Key))
                        .Order()
                        .ToList();

                    removed = await effects.Reachability.Removed.LongCountAsync(cancellation);
                },
                token);

        var after = await PairsAsync(study, token);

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
    public async Task TrackedHostEndpointAndNodeChangesUseActualSavedInput(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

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

        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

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
        observations.Add(!await study.ReachableAsync(1, 2, token));
        context.Add(edge);
        await context.SaveGraphHostChangesAsync(inner => context.SaveChangesAsync(inner), token);
        observations.Add(await study.ReachableAsync(1, 2, token));
        edge.ToId = 3;
        await context.SaveGraphHostChangesAsync(inner => context.SaveChangesAsync(inner), token);
        observations.Add(!await study.ReachableAsync(1, 2, token));
        observations.Add(await study.ReachableAsync(1, 3, token));
        context.Remove(edge);
        await context.SaveGraphHostChangesAsync(inner => context.SaveChangesAsync(inner), token);
        observations.Add(!await study.ReachableAsync(1, 3, token));
        var removed = await context
            .Set<NativeNode>()
            .SingleAsync(node => node.GraphId == 7 && node.Id == 2, token);

        context.Remove(removed);
        await context.SaveGraphHostChangesAsync(inner => context.SaveChangesAsync(inner), token);
        observations.Add(!await study.ReachableAsync(2, 2, token));
        observations.Add(await study.ReachableAsync(1, 1, token));

        // Assert
        Assert.All(observations, Assert.True);
        Assert.Equal(2, study.Refreshes);
        Assert.Equal(4, study.MutationUpdates);
    }

    /// <summary>Actual Host instance end/reintroduction never turns missing required identity into false.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task GraphAndNodeEndReintroductionRechecksActualRequiredInstance(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveChangesAsync(token);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var study = new NativeDynamicReachabilityStudy(host, (StudyReachabilityStrategy)strategy);

        // Act
        var before = await study.ReachableAsync(1, 1, token);
        await host
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7)
            .ExecuteDeleteAsync(token);

        await host
            .Set<NativeGraphInstance>()
            .Where(instance => instance.Id == 7)
            .ExecuteDeleteAsync(token);

        var missing = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, token));
        var invalidated = Record.Exception(() => { _ = study.Index; });
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveGraphHostChangesAsync(inner => host.SaveChangesAsync(inner), token);
        var reintroduced = await study.ReachableAsync(1, 1, token);

        // Assert
        Assert.True(before);
        Assert.IsType<InvalidOperationException>(missing);
        Assert.IsType<InvalidOperationException>(invalidated);
        Assert.True(reintroduced);
        Assert.Equal(2, study.Refreshes);
    }

    private static async Task<HashSet<(long Source, long Target)>> PairsAsync(
        NativeDynamicReachabilityStudy study,
        CancellationToken token
    )
    {
        var result = new HashSet<(long Source, long Target)>();

        for (var source = 1L; source <= 3; source++)
        {
            var reached = await study.ReachedAsync(source, false, token);

            foreach (var target in reached)
            {
                result.Add((source, target));
            }
        }

        return result;
    }
}
