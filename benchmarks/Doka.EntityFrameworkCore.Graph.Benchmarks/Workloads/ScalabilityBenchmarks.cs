namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures the existing complete 10k/100k public workload through BDN warmup and repetitions.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("Scalability", "V01")]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class ScalabilityBenchmarks : NativeBenchmarkCase
{
    private bool Adjacency => !IsReference;

    /// <summary>Gets or sets the actual authoritative edge population.</summary>
    [Params(10_000, 100_000)]
    public int Edges { get; set; } = 10_000;

    private protected override async Task VerifyAsync(
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(cancellationToken);
        var mismatch = GraphScaleExpectations.Mismatch(result, Edges);

        if (mismatch is not null)
        {
            throw new InvalidOperationException("The scalability fixture violated " + mismatch + ".");
        }
    }

    private protected override void Configure(
        ModelBuilder model
    ) => GraphScalabilityWorkload.Configure(model, Adjacency);

    private protected override Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        if (Database.IsSqlite)
        {
            throw new NotSupportedException(
                "The shared server-side 100k workload qualifies MySQL/MariaDB and PostgreSQL.");
        }

        return GraphScalabilityWorkload.SeedAsync(host, Edges, Database.IsPostgres, cancellationToken);
    }

    /// <summary>Includes public rebuild, read/count/page, local writes, coordinated Host writes and rollback.</summary>
    [Benchmark(Baseline = true)]
    public Task<long> Reference() => Execute(CancellationToken.None);

    /// <summary>Executes the selected candidate over the same authoritative workload.</summary>
    [Benchmark]
    public Task<long> Candidate() => Execute(CancellationToken.None);

    private async Task<long> Execute(
        CancellationToken cancellationToken
    )
    {
        var result = await RunAsync(cancellationToken);

        return result.AuthoritativeEdges + result.TotalCount.GetValueOrDefault();
    }

    private async Task<GraphScaleOutcome> RunAsync(
        CancellationToken cancellationToken
    )
    {
        await using var host = Database.CreateContext();

        // WHY: Native counter snapshots belong to structural tests, not the BDN allocation boundary.
        return await GraphScalabilityWorkload.ExecuteAsync(
            host,
            Edges,
            Adjacency,
            Database.Isolation,
            null,
            null,
            cancellationToken,
            commit: false);
    }
}
