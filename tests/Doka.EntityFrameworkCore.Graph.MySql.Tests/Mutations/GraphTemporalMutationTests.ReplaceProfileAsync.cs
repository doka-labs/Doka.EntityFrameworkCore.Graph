namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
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
}
