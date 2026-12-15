namespace Doka.Graph.Providers.Tests;

/// <summary>Compares the same native windows/profiles through conservative and proved reduced journey state.</summary>
public sealed class ProviderJourneyComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderJourneyComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Enumerates native inputs for both optima, waiting, affine profiles and a zero-duration cycle.</summary>
    public static TheoryData<string, string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var scenario in new[] { "constant", "waiting", "affine", "nonfifo" })
                {
                    cases.Add(target.Alias, scenario, false);
                    cases.Add(target.Alias, scenario, true);
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks full native-source owners and the cost/hop result without machine-dependent gates.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Capture_NativeProfiles_PreserveBothObjectivesAndReleaseBothStateStrategies(
        string target,
        string scenario,
        bool fastest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var commands = new ProviderStructuralComparisonTests.CandidateCommands();
        await using var host = CreateHost(database, native, commands);
        await ProviderSeed.InitializeAsync(host, cancellationToken, JourneyEdges());

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var durations = ProviderGraph.Fixed;
        var waiting = scenario == "waiting"
            ? JourneyWaiting.Allow(null, null)
            : JourneyWaiting.Forbidden;

        if (scenario == "waiting")
        {
            await writer
                .Edge(12)
                .Availability
                .ReplaceAsync(ProviderSeed.Windows(epoch.AddTicks(50), epoch.AddTicks(1000)), cancellationToken);

            await writer
                .Edge(13)
                .Availability
                .ReplaceAsync(ProviderSeed.Windows(epoch.AddTicks(100), epoch.AddTicks(1000)), cancellationToken);
        }
        else if (scenario is "affine" or "nonfifo")
        {
            durations = ProviderGraph.Profile;
            await writer
                .Edge(13)
                .Availability
                .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

            await writer
                .Edge(14)
                .Availability
                .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

            var end = epoch.AddTicks(
                scenario == "nonfifo"
                    ? 50
                    : 100);

            await writer
                .Edge(11)
                .Availability
                .ReplaceAsync(ProviderSeed.Windows(epoch, end), cancellationToken);

            await writer
                .Edge(11)
                .WithDurations(durations)
                .ReplaceProfileAsync(AffineProfile(epoch, end, scenario), cancellationToken);

            await writer
                .Edge(12)
                .Availability
                .ReplaceAsync(ProviderSeed.Windows(epoch, epoch.AddTicks(400)), cancellationToken);

            await writer
                .Edge(12)
                .WithDurations(durations)
                .ReplaceProfileAsync(ZeroDurationProfile(epoch), cancellationToken);
        }

        var reference = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var candidate = new GraphJourneyDiagnostics { Observations = new GraphExecutionObservations() };
        var baseline = JourneyQuery(host, durations, waiting, GraphJourneyReduction.None, reference);
        var reduced = JourneyQuery(host, durations, waiting, GraphJourneyReduction.All, candidate);
        commands.Enabled = true;

        // Act
        var referenceNativeStart = native.Capture();
        var first = fastest
            ? await baseline.FastestAsync(cancellationToken)
            : await baseline.EarliestArrivalAsync(cancellationToken);

        var referenceNative = native
            .Capture()
            .Since(referenceNativeStart);

        var referenceCommands = commands.Drain();
        var candidateNativeStart = native.Capture();
        var second = fastest
            ? await reduced.FastestAsync(cancellationToken)
            : await reduced.EarliestArrivalAsync(cancellationToken);

        var candidateNative = native
            .Capture()
            .Since(candidateNativeStart);

        var candidateCommands = commands.Drain();
        commands.Enabled = false;
        WriteComparison(
            target,
            scenario,
            fastest,
            Report(reference, referenceCommands.Length),
            referenceNative,
            Report(candidate, candidateCommands.Length),
            candidateNative,
            first);

        // Assert
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.Journey?.Count, second.Journey?.Count);
        Assert.Equal(
            fastest
                ? first.Journey?.Duration.Ticks
                : first.Journey?.ArrivalUtc.Ticks,
            fastest
                ? second.Journey?.Duration.Ticks
                : second.Journey?.ArrivalUtc.Ticks);

        Assert.True(reference.Snapshot!.IsValid);
        Assert.True(candidate.Snapshot!.IsValid);
        Assert.Equal(0, reference.Snapshot.ObservedRetained);
        Assert.Equal(0, candidate.Snapshot.ObservedRetained);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static ProviderContext CreateHost(
        ProviderDatabase database,
        ProviderNativeCommandProbe native,
        ProviderStructuralComparisonTests.CandidateCommands commands
    ) => database.CreateContext<ProviderContext>(
        options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(commands)
                .Options),
        sharedConnection: native.Connection);

    /// <summary>Builds two two-hop routes, a slower direct edge and a zero-duration cycle at the middle node.</summary>
    private static ProviderEdge[] JourneyEdges()
    {
        var firstEdge = ProviderSeed.Edge(11, 1, 2);
        var secondEdge = ProviderSeed.Edge(12, 2, 4);
        var directEdge = ProviderSeed.Edge(13, 1, 4);
        var cycleEdge = ProviderSeed.Edge(14, 2, 2);
        firstEdge.Duration = TimeSpan.FromTicks(20);
        secondEdge.Duration = TimeSpan.FromTicks(20);
        directEdge.Duration = TimeSpan.FromTicks(10);
        cycleEdge.Duration = TimeSpan.Zero;

        return [firstEdge, secondEdge, directEdge, cycleEdge];
    }

    private static GraphDurationProfile AffineProfile(
        DateTime epoch,
        DateTime end,
        string scenario
    ) => GraphDurationProfile.Create(
    [
        new GraphDurationSection.Affine(
            new GraphTimeWindow(epoch, end),
            TimeSpan.FromTicks(100),
            epoch,
            scenario == "nonfifo"
                ? -2
                : 1,
            1),
    ]);

    private static GraphDurationProfile ZeroDurationProfile(
        DateTime epoch
    ) => GraphDurationProfile.Create(
    [
        new GraphDurationSection.Constant(new GraphTimeWindow(epoch, epoch.AddTicks(400)), TimeSpan.Zero),
    ]);

    private static GraphJourneyQuery<long, long, long> JourneyQuery(
        ProviderContext host,
        GraphDurations durations,
        JourneyWaiting waiting,
        GraphJourneyReduction rules,
        GraphJourneyDiagnostics diagnostics
    )
    {
        var epoch = ProviderSeed.Epoch;

        return ProviderSeed
            .Scope(host)
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 100000,
                    MaxRetainedSearchStates = 100000,
                    Algorithms = new GraphAlgorithmOptions
                    {
                        JourneyReductions = rules,
                        JourneyDiagnostics = diagnostics,
                    },
                })
            .JourneysBetween(1, 4, durations, GraphEdgeAvailabilityRule.AtDeparture, waiting)
            .DepartNoEarlierThan(epoch)
            .FirstDepartureNoLaterThan(epoch.AddTicks(40))
            .ArrivalNoLaterThan(epoch.AddTicks(400));
    }

    private void WriteComparison(
        string target,
        string scenario,
        bool fastest,
        object referenceState,
        ProviderNativeCommandProbe.Sample referenceNative,
        object candidateState,
        ProviderNativeCommandProbe.Sample candidateNative,
        GraphJourneyResult<long, long, long> first
    ) => _output.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                Comparison = "V15",
                Target = target,
                Scenario = scenario,
                Fastest = fastest,
                Reference = new
                {
                    State = referenceState,
                    Native = referenceNative,
                },
                Candidate = new
                {
                    State = candidateState,
                    Native = candidateNative,
                },
                Result = new
                {
                    Outcome = first.Outcome.ToString(),
                    Hops = first.Journey?.Count,
                    DurationTicks = first.Journey?.Duration.Ticks,
                    ArrivalTicks = first.Journey?.ArrivalUtc.Ticks,
                },
            }));

    private static object Report(
        GraphJourneyDiagnostics diagnostics,
        int commands
    ) => new
    {
        Commands = commands,
        diagnostics.Generated,
        diagnostics.Admitted,
        diagnostics.Discarded,
        diagnostics.Expanded,
        diagnostics.Dominated,
        diagnostics.Plateaus,
        diagnostics.TranslationUsed,
        diagnostics.SourceReads,
        diagnostics.TemporalOpens,
        diagnostics.Snapshot!.ObservedPeak,
        diagnostics.Snapshot.Acquired,
        diagnostics.Snapshot.Released,
        Arena = diagnostics.Snapshot.Capacity(GraphObservationStorage.ArenaSlots),
        Map = diagnostics.Snapshot.Capacity(GraphObservationStorage.StateKeyEntries),
        Ordered = diagnostics.Snapshot.Capacity(GraphObservationStorage.OrderedAgenda),
        Fair = diagnostics.Snapshot.Capacity(GraphObservationStorage.FairAgenda),
        Projections = diagnostics.Snapshot.Capacity(GraphObservationStorage.ProjectionSlots),
        Durations = diagnostics.Snapshot.Capacity(GraphObservationStorage.DurationRows),
        Availability = diagnostics.Snapshot.Capacity(GraphObservationStorage.AvailabilityRows),
        CollectorArrayCount = GraphExecutionObservations.FixedArrayCount,
        CollectorLongSlots = GraphExecutionObservations.FixedLongSlots,
    };
}
