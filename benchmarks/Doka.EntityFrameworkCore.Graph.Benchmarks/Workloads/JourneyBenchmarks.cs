namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures V15 conservative and qualified state handling against actual stored temporal profiles.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Journeys", "V15")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class JourneyBenchmarks : NativeBenchmarkCase
{
    /// <summary>Gets or sets the complete time-dependent fixture profile.</summary>
    [Params(
        "constant",
        "waiting",
        "affine",
        "nonfifo",
        "revisit-fixed",
        "revisit-1",
        "revisit-128",
        "revisit-129",
        "revisit-1024")]
    public string Profile { get; set; } = "constant";

    private int? RevisitSections => Profile switch
    {
        "revisit-fixed" => 0,
        "revisit-1" => 1,
        "revisit-128" => 128,
        "revisit-129" => 129,
        "revisit-1024" => 1024,
        _ => null,
    };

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
            (_, false) when RevisitSections.HasValue => GraphBenchmarkModel.Epoch.Ticks + 100,
            (_, true) when RevisitSections.HasValue => 100,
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
        var revisitSections = RevisitSections;

        if (revisitSections.HasValue)
        {
            await BenchmarkSeed.InsertAsync(
                host,
                "BenchmarkEdges",
                [("Id", 4L), ("GraphId", 7L), ("Source", 2L), ("Target", 2L)],
                cancellationToken);
        }

        var epoch = GraphBenchmarkModel.Epoch;
        var linear = Profile is "affine" or "nonfifo";
        var firstEnd = epoch.AddTicks(
            Profile == "nonfifo"
                ? 50
                : 100);

        if (Profile == "waiting"
            || revisitSections.HasValue)
        {
            // WHY: With a fixed departure and no waiting, the onward edge opens only on the third visit
            // to node 2. Both the fixed and the profiled workloads must traverse the same two loops.
            var start = epoch.AddTicks(
                revisitSections.HasValue
                    ? 60
                    : 50);

            var end = epoch.AddTicks(400);
            await host
                .Set<BenchmarkEdge>()
                .Where(edge => edge.Id == 2)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(edge => edge.Start, start)
                        .SetProperty(edge => edge.End, end),
                    cancellationToken);
        }
        else if (linear)
        {
            await host
                .Set<BenchmarkEdge>()
                .Where(edge => edge.Id == 1)
                .ExecuteUpdateAsync(update => update.SetProperty(edge => edge.End, firstEnd), cancellationToken);
        }

        // WHY: These sections are Host-owned. As with the edge seed, populate the empty fixture directly.
        // Measuring read-side scaling must not require coordinating a Host mutation per section.
        var last = revisitSections.HasValue
            ? 4
            : 3;

        for (var edge = 1; edge <= last; edge++)
        {
            var count = edge == 4
                ? Math.Max(1, revisitSections.GetValueOrDefault())
                : 1;

            var duration = linear
                ? TimeSpan.Zero
                : TimeSpan.FromTicks(20);

            var rate = 0L;
            var end = epoch.AddDays(1);

            if (linear && edge == 1)
            {
                duration = TimeSpan.FromTicks(100);
                rate = Profile == "nonfifo"
                    ? -2
                    : 1;

                end = firstEnd;
            }

            await SeedSectionsAsync(
                host,
                edge,
                count,
                duration,
                rate,
                end,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task SeedSectionsAsync(
        GraphBenchmarkContext host,
        long edge,
        int count,
        TimeSpan duration,
        long rate,
        DateTime end,
        CancellationToken cancellationToken
    )
    {
        var helper = host.GetService<ISqlGenerationHelper>();
        string[] columns = ["GraphId", "EdgeId", "Start", "End", "Kind", "BaseDuration", "Origin", "Change", "Elapsed"];
        var names = string.Join(",", columns.Select(helper.DelimitIdentifier));
        var epoch = GraphBenchmarkModel.Epoch;
        var kind = rate == 0
            ? GraphDurationSectionKind.Constant
            : GraphDurationSectionKind.Linear;

        // WHY: Bind all values on the fixture transaction. At most 64 rows keep even the smallest
        // parameter allowance sufficient. Only provider-quoted identifiers and placeholders enter SQL.
        for (var offset = 0; offset < count; offset += 64)
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = host.Database.GetCommandTimeout() ?? 0;
            var rows = new string[Math.Min(count - offset, 64)];

            for (var row = 0; row < rows.Length; row++)
            {
                var index = offset + row;
                var start = epoch.AddSeconds(index);
                var until = index == count - 1
                    ? end
                    : epoch.AddSeconds(index + 1);

                // WHY: Distinct durations keep adjacent sections separate in the canonical profile.
                rows[row] = $"""
                    ({Bind(7L)}, {Bind(edge)}, {Bind(start)}, {Bind(until)}, {Bind((int)kind)},
                        {Bind(duration.Ticks + index)}, {Bind(epoch)}, {Bind(rate)}, {Bind(1L)})
                    """;
            }

            command.CommandText = $"""
                INSERT INTO {helper.DelimitIdentifier("BenchmarkSections")} ({names})
                VALUES {string.Join(",", rows)}
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);

            string Bind(
                object value
            )
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@seed" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameter.Value = value;
                command.Parameters.Add(parameter);

                return parameter.ParameterName;
            }
        }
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
            var durations = Profile is "affine" or "nonfifo" || RevisitSections > 0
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
                .FirstDepartureNoLaterThan(
                    RevisitSections.HasValue
                        ? epoch
                        : epoch.AddTicks(40))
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
