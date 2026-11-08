namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V15 conservative and qualified state handling against actual stored temporal profiles.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Journeys", "V15")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class JourneyBenchmarks : NativeBenchmarkCase
{
    /// <summary>Gets or sets the complete time-dependent fixture profile.</summary>
    [Params("constant", "waiting", "affine", "nonfifo")]
    public string Profile { get; set; } = "constant";

    private bool Reduced => !IsReference;

    /// <summary>Gets or sets fastest duration versus earliest arrival.</summary>
    [Params(false, true)]
    public bool Fastest { get; set; }

    private protected override Task VerifyAsync(
        CancellationToken cancellationToken
    ) => VerifyResultAsync(
        Execute,
        (Profile, Fastest) switch
        {
            ("waiting", false) => GraphBenchmarkModel.Epoch.Ticks + 90,
            ("affine", false) => GraphBenchmarkModel.Epoch.Ticks + 100,
            (_, false) => GraphBenchmarkModel.Epoch.Ticks + 60,
            ("affine", true) => 100,
            ("nonfifo", true) => 20,
            _ => 60,
        },
        cancellationToken
    );

    private protected override void Configure(
        ModelBuilder model
    ) => GraphBenchmarkModel.Configure(model, temporal: true);

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await GraphBenchmarkModel.SeedAsync(host, 4, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);
        var graph = host
            .Graph<BenchmarkGraph>()
            .InGraph(7L)
            .Structural();

        var epoch = GraphBenchmarkModel.Epoch;

        if (Profile == "waiting")
        {
            await graph
                .Mutations()
                .Edge(2L)
                .Availability
                .ReplaceAsync(
                    GraphWindowSet.Create(
                        [new GraphTimeWindow(epoch.AddTicks(50), epoch.AddTicks(400))]),
                    cancellationToken: cancellationToken);
        }

        if (Profile is "affine" or "nonfifo")
        {
            var end = epoch.AddTicks(
                Profile == "nonfifo"
                    ? 50
                    : 100);

            await graph
                .Mutations()
                .Edge(1L)
                .Availability
                .ReplaceAsync(
                    GraphWindowSet.Create(
                        [new GraphTimeWindow(epoch, end)]),
                    cancellationToken: cancellationToken);

            await graph
                .Mutations()
                .Edge(1L)
                .WithDurations(GraphBenchmarkModel.ProfileDuration)
                .ReplaceProfileAsync(
                    GraphDurationProfile.Create(
                    [
                        new GraphDurationSection.Affine(
                            new GraphTimeWindow(epoch, end),
                            TimeSpan.FromTicks(100),
                            epoch,
                            Profile == "nonfifo"
                                ? -2
                                : 1,
                            1),
                    ]),
                    cancellationToken: cancellationToken);

            for (var edge = 2L; edge <= 3; edge++)
            {
                await graph
                    .Mutations()
                    .Edge(edge)
                    .WithDurations(GraphBenchmarkModel.ProfileDuration)
                    .ReplaceProfileAsync(
                        GraphDurationProfile.Create(
                        [
                            new GraphDurationSection.Constant(
                                new GraphTimeWindow(epoch, epoch.AddDays(1)),
                                TimeSpan.Zero),
                        ]),
                        cancellationToken: cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken: cancellationToken);
    }

    /// <summary>Measures native availability/duration reads through final ownership release for both optima.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private Task<long> Execute(
        CancellationToken cancellationToken
    ) => InFrameAsync(
        async (host, callbackCancellationToken) =>
        {
            var epoch = GraphBenchmarkModel.Epoch;
            var durations = Profile is "affine" or "nonfifo"
                ? GraphBenchmarkModel.ProfileDuration
                : GraphBenchmarkModel.FixedDuration;

            var graph = host
                .Graph<BenchmarkGraph>()
                .InGraph(7L)
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 1_000_000,
                        Algorithms = GraphComparisonChoices.Journeys(Reduced),
                    });

            var query = graph
                .JourneysBetween(
                    1L,
                    4L,
                    durations,
                    GraphEdgeAvailabilityRule.AtDeparture,
                    Profile == "waiting"
                        ? JourneyWaiting.Allow(null, null)
                        : JourneyWaiting.Forbidden)
                .DepartNoEarlierThan(epoch)
                .FirstDepartureNoLaterThan(epoch.AddTicks(40))
                .ArrivalNoLaterThan(epoch.AddTicks(400));

            var result = Fastest
                ? await query.FastestAsync(cancellationToken: callbackCancellationToken)
                : await query.EarliestArrivalAsync(
                    cancellationToken: callbackCancellationToken);

            // WHY: Equal fastest duration/hops leaves departure unconstrained; validate the selected
            // optimum rather than imposing an unpromised earliest-arrival witness tie.
            return Fastest
                ? result.Journey?.Duration.Ticks ?? -1
                : result.Journey?.ArrivalUtc.Ticks ?? -1;
        },
        cancellationToken
    );
}
