namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphTemporalMutationTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_profile = new("profile");
    private readonly GraphDatabaseFixture _fixture;

    public GraphTemporalMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_Withdraw_SplitsOwnedWindowsAndKeepsIdentityPayloadAndProfile(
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

        var writer = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations();

        // Act
        var receipt = await writer
            .Edge(101)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start.AddMinutes(30), s_start.AddHours(1))]),
                cancellationToken);

        var windows = await context
            .Set<Window>()
            .AsNoTracking()
            .OrderBy(row => row.Start)
            .ToListAsync(cancellationToken);

        var edge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var sections = await context
            .Set<Section>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(2, windows.Count);
        Assert.Equal(s_start, GraphRelationalFeatureDecoding.StoredUtc(windows[0].Start));
        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(windows[0].End));
        Assert.Equal(s_start.AddHours(1), GraphRelationalFeatureDecoding.StoredUtc(windows[1].Start));
        Assert.Equal(s_start.AddHours(2), GraphRelationalFeatureDecoding.StoredUtc(windows[1].End));
        Assert.Equal("retained", edge.Payload);
        Assert.Equal(101, edge.Id);
        Assert.Equal(1, sections);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_EmptyReplacement_RetainsEdgeAndIndependentData(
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

        // Act
        var receipt = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var windows = await context
            .Set<Window>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var edge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var sections = await context
            .Set<Section>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(0, windows);
        Assert.Equal("retained", edge.Payload);
        Assert.Equal(1, sections);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_SingleInterval_SplitIsDistinctAndPreservesActualOwner(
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

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Node(1)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken));

        var node = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.UnrepresentableTemporalResult,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(node.Present);
        Assert.Null(node.Start);
        Assert.Null(node.End);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_EmptySingleInterval_UsesPresenceWithoutDeletingNode(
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

        // Act
        var receipt = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Node(1)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var node = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.False(node.Present);
        Assert.Null(node.Start);
        Assert.Null(node.End);
        Assert.Equal(
            2,
            await context
                .Set<Node>()
                .AsNoTracking()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceProfileAsync_CoverageFailure_RestoresFeatureRowsAndOuterTransaction(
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

        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start, s_start.AddHours(1)),
                TimeSpan.FromMinutes(2)),
        ]);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken));

        var rows = await context
            .Set<Section>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var edge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        var row = Assert.Single(rows);
        Assert.Equal(TimeSpan.FromMinutes(1), row.Duration);
        Assert.Equal(s_start.AddHours(2), GraphRelationalFeatureDecoding.StoredUtc(row.End));
        Assert.Equal("retained", edge.Payload);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceProfileAsync_RequiredFifo_RejectsOvertakingReplacementBeforePartialEffects(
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

        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(s_start, s_start.AddHours(1)), TimeSpan.FromHours(2)),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start.AddHours(1), s_start.AddHours(2)),
                TimeSpan.Zero),
        ]);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken));

        var rows = await context
            .Set<Section>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphDurationFailureReason.NonFifo,
            Assert.IsType<GraphDurationException>(failure)
                .DurationReason);

        var row = Assert.Single(rows);
        Assert.Equal(TimeSpan.FromMinutes(1), row.Duration);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task SaveGraphHostChangesAsync_HostWindowExtension_ChecksUnchangedProfileAndRollsBackActualSavedValues(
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

        var row = await context
            .Set<Window>()
            .SingleAsync(cancellationToken);

        row.End = s_start.AddHours(3);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChangesAsync,
            cancellationToken));

        var actual = await context
            .Set<Window>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(s_start.AddHours(2), GraphRelationalFeatureDecoding.StoredUtc(actual.End));
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task SaveGraphHostChangesAsync_HostNegativeSection_IsValidatedWithoutAdjacencyOrPrivateProofs(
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

        var row = await context
            .Set<Section>()
            .SingleAsync(cancellationToken);

        row.Duration = TimeSpan.FromTicks(-1);

        // Act
        var failure = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChangesAsync,
            cancellationToken));

        var actual = await context
            .Set<Section>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(TimeSpan.FromMinutes(1), actual.Duration);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_RecurrenceWithdrawal_AddsRuleLocalCutsAndRepeatIsUnchanged(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("DELETE FROM TemporalMutationWindows", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var availability = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability;

        var cut = GraphWindowSet.Create([new GraphTimeWindow(s_start.AddMinutes(30), s_start.AddHours(1))]);

        // Act
        var changed = await availability.WithdrawAsync(cut, cancellationToken);
        var unchanged = await availability.WithdrawAsync(cut, cancellationToken);
        var cuts = await context
            .Set<Cut>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var rules = await context
            .Set<Rule>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        var singleCut = Assert.Single(cuts);
        Assert.Equal(1, singleCut.RuleId);
        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(singleCut.Start));
        var rule = Assert.Single(rules);
        Assert.True(rule.Enabled);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_ExplicitRecurrence_ClearAssignsDisabledStateAndKeepsHostRow(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var changed = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var rule = await context
            .Set<Rule>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var count = await context
            .Set<Edge>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.False(rule.Enabled);
        Assert.Equal(1, count);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_ReplacingIndependentHostWindow_IsRejectedWithoutRewritingIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationIndependentWindows (GraphId,EdgeId,Start,End)
            VALUES (7,101,'2026-11-02 10:30:00','2026-11-02 11:00:00')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

        var independent = await context
            .Set<IndependentWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var owned = await context
            .Set<Window>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(independent.Start));
        Assert.Equal(1, owned);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceProfileAsync_ProfileReplacement_ValidatesUnchangedIndependentSectionsBeforeSuccess(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationIndependentSections (GraphId,EdgeId,Start,End,Kind,Duration,
            `Origin`,`Change`,`Elapsed`)
            VALUES (7,101,'2026-11-02 11:00:00','2026-11-02 12:00:00',0,600000000,'2026-11-02 10:00:00',0,1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start, s_start.AddHours(2)),
                TimeSpan.FromMinutes(2)),
        ]);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken));

        var independent = await context
            .Set<IndependentSection>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var owned = await context
            .Set<Section>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(TimeSpan.FromMinutes(1), independent.Duration);
        Assert.Equal(TimeSpan.FromMinutes(1), owned.Duration);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceProfileAsync_AffineProfileReplacement_PersistsExactFunctionAndIdempotentRepeat(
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

        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(s_start, s_start.AddHours(2)),
                TimeSpan.FromMinutes(1),
                s_start,
                1,
                3),
        ]);

        var duration = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .WithDurations(s_profile);

        // Act
        var changed = await duration.ReplaceProfileAsync(replacement, cancellationToken);
        var unchanged = await duration.ReplaceProfileAsync(replacement, cancellationToken);
        var stored = await context
            .Set<Section>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var restored = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(
                    GraphRelationalFeatureDecoding.StoredUtc(stored.Start),
                    GraphRelationalFeatureDecoding.StoredUtc(stored.End)),
                stored.Duration,
                GraphRelationalFeatureDecoding.StoredUtc(stored.Origin),
                stored.Change,
                stored.Elapsed),
        ]);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(replacement.GetDuration(s_start.AddTicks(1)), restored.GetDuration(s_start.AddTicks(1)));
        Assert.Equal(replacement.PreparedSections[0].Function, restored.PreparedSections[0].Function);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExtendAsync_PrivateVersions_PreserveEffectiveNoopsAndRejectStaleAvailabilityUpdates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, versions: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(101);

        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var unchanged = await edge
            .IfVersion(before)
            .Availability
            .ExtendAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken);

        var noopVersion = await edge.ReadVersionAsync(cancellationToken);
        var changed = await edge
            .IfVersion(before)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddMinutes(30))]),
                cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(before.Export(), noopVersion.Export());
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceProfileAsync_FailedProfileReplacement_RestoresPrivateOwnerVersion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, versions: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(101);

        var before = await edge.ReadVersionAsync(cancellationToken);
        var incomplete = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(s_start, s_start.AddHours(1)), TimeSpan.Zero),
        ]);

        // Act
        var failure = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .WithDurations(s_profile)
            .ReplaceProfileAsync(incomplete, cancellationToken));

        var after = await edge.ReadVersionAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExtendAsync_UnboundedDailyRule_ProvesCoveredExtensionsFromOnlyTheFiniteInputDemand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("DELETE FROM TemporalMutationWindows", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "UPDATE TemporalMutationSections SET Start=NULL,End=NULL",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',NULL)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var availability = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 5000 })
            .Mutations()
            .Edge(101)
            .Availability;

        using var observation = database.Probe.Observe();

        // Act
        var first = await availability.ExtendAsync(
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(
                    s_start.AddDays(1),
                    s_start
                        .AddDays(1)
                        .AddHours(1)),
            ]),
            cancellationToken);

        var firstCommands = database.Probe.Commands.Count(command => command.Sql.Contains(
            "TemporalMutationRules",
            StringComparison.Ordinal));

        using var repeated = database.Probe.Observe();
        var distant = await availability.ExtendAsync(
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(
                    s_start.AddYears(100),
                    s_start
                        .AddYears(100)
                        .AddHours(1)),
            ]),
            cancellationToken);

        var distantCommands = database.Probe.Commands.Count(command => command.Sql.Contains(
            "TemporalMutationRules",
            StringComparison.Ordinal));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, first.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, distant.Outcome);
        Assert.True(firstCommands > 0);
        Assert.Equal(firstCommands, distantCommands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_Feature_ChangesReplaceExistingDerivedRowsAndRepeatedStateKeepsOneTopology(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, adjacency: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        var windows = GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start, s_start.AddHours(2)),
                TimeSpan.FromMinutes(2)),
        ]);

        var edge = graph
            .Mutations()
            .Edge(101);

        // Act
        var availability = await edge.Availability.WithdrawAsync(windows, cancellationToken);
        var duration = await edge
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken);

        var unchanged = await edge
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken);

        var reachable = await graph.CanReachAsync(1, 2, cancellationToken);
        var owners = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `TemporalMutationAdj_MultiOwner`",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `TemporalMutationAdj_MultiArc`",
            cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, availability.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, duration.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.True(reachable);
        Assert.Equal(1, owners);
        Assert.Equal(1, arcs);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigureAdjacency(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<TemporalGraph>(graph => graph.Adjacency(storage => storage.ToTables("TemporalMutationAdj_")));
    }

    private static void ConfigureVersioned(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<TemporalGraph>(graph => graph
            .PrivateInstanceProofs(proofs => proofs
                .Version()
                .Incarnation()
                .ToTable("TemporalMutationInstanceProofs"))
            .Edges<Edge>(source => source
                .PrivateProofs(proofs => proofs
                    .Version()
                    .Incarnation()
                    .ToTable("TemporalMutationEdgeProofs"))));
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool versions = false,
        bool adjacency = false
    )
    {
        Action<ModelBuilder> configure = adjacency switch
        {
            true => ConfigureAdjacency,
            _ when versions => ConfigureVersioned,
            _ => Configure,
        };

        var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO TemporalMutationGraphs VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationNodes (GraphId,Id,Present,Start,End)
            VALUES (7,1,1,NULL,NULL),(7,2,1,NULL,NULL)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO TemporalMutationEdges (GraphId,Id,Source,Target,Payload) VALUES (7,101,1,2,'retained')""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationWindows (GraphId,EdgeId,Start,End)
            VALUES (7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationSections (GraphId,EdgeId,Start,End,Kind,Duration,`Origin`,`Change`,
            `Elapsed`) VALUES (7,101,'2026-11-02 10:00:00','2026-11-02 12:00:00',0,600000000,
            '2026-11-02 10:00:00',0,1)
            """,
            cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Population>()
            .ToTable("TemporalMutationGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("TemporalMutationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("TemporalMutationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Window>()
            .ToTable("TemporalMutationWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Section>()
            .ToTable("TemporalMutationSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Section>()
            .Property(row => row.Duration)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        model
            .Entity<IndependentWindow>()
            .ToTable("TemporalMutationIndependentWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentSection>()
            .HasBaseType((Type?)null)
            .ToTable("TemporalMutationIndependentSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentSection>()
            .Property(row => row.Duration)
            .HasConversion(
                value => value.Ticks,
                value => TimeSpan.FromTicks(value));

        model
            .Entity<Rule>()
            .ToTable("TemporalMutationRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<Cut>()
            .ToTable("TemporalMutationCuts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model.HasGraph<TemporalGraph>(graph =>
        {
            graph
                .HasIdentity("native.temporal.mutations")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Population>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .Validity(validity => validity
                    .SingleInterval(row => row.Start, row => row.End)
                    .HasPresence(row => row.Present)));

            graph.Edges<Edge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<Window>(window => window
                        .GraphOwnedRows()
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.Start, row => row.End))
                    .Intervals<IndependentWindow>(window => window
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.Start, row => row.End))
                    .Recurring<Rule>(rule => rule
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.EdgeId)
                        .HasRuleKey(row => row.Id)
                        .WhereSource(row => row.Enabled)
                        .OnClearSet(row => row.Enabled, false)
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.Start, row.End),
                            TimeSpan.FromDays(1),
                            new GraphRecurrenceBounds(row.Count, null, null)))
                        .Exceptions<Cut>(cut => cut
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasRuleKey(row => row.RuleId)
                            .HasWindow(row => row.Start, row => row.End))))
                .Durations(
                    s_profile,
                    duration => duration
                        .RequireFifo()
                        .Segments<Section>(section => section
                            .GraphOwnedRows()
                            .HasGraphKey(row => row.GraphId)
                            .HasEdgeKey(row => row.EdgeId)
                            .HasWindow(row => row.Start, row => row.End)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration)
                            .HasLinearOrigin(row => row.Origin)
                            .HasLinearRate(row => row.Change, row => row.Elapsed))
                        .Segments<IndependentSection>(section => section
                            .HasGraphKey(row => row.GraphId)
                            .HasEdgeKey(row => row.EdgeId)
                            .HasWindow(row => row.Start, row => row.End)
                            .HasKind(row => row.Kind)
                            .HasBaseDuration(row => row.Duration)
                            .HasLinearOrigin(row => row.Origin)
                            .HasLinearRate(row => row.Change, row => row.Elapsed))));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TemporalGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public bool Present { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Window
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class Section
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Duration { get; set; }
        public DateTime Origin { get; set; }
        public long Change { get; set; }
        public long Elapsed { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentSection : Section;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentWindow
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long EdgeId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public bool Enabled { get; set; }
        public long? Count { get; set; } = 1;
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Cut
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long RuleId { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
