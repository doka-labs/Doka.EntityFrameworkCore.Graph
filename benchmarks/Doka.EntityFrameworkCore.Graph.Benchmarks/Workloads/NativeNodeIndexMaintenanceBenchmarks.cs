using BenchmarkDotNet.Helpers;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures the actual EF Host-save footprint of individual and combined indexes against no indexes.</summary>
[MemoryDiagnoser]
[InvocationCount(1, unrollFactor: 1)]
[BenchmarkCategory("NodeIndex", "NativeMaintenance")]
public partial class NativeNodeIndexMaintenanceBenchmarks : NativeBenchmarkCase
{
    private MaintenanceContext? _host;
    private Guid? _oldKd;
    private Guid? _oldOrdered;
    private bool _saved;
    private IDbContextTransaction? _transaction;

    /// <summary>Gets or sets the source population; large workloads require an explicit measurement run.</summary>
    [Params(256, 100000)]
    public int Nodes { get; set; } = 256;

    /// <summary>Gets or sets explicit process or database storage for the candidate's synchronous indexes.</summary>
    [Params(GraphNodeIndexStorage.Process, GraphNodeIndexStorage.Database)]
    public GraphNodeIndexStorage Storage { get; set; } = GraphNodeIndexStorage.Process;

    /// <summary>Gets or sets the exact index declarations active during the measured save.</summary>
    [Params("Ordered", "Kd", "Both")]
    public string Indexes { get; set; } = "Both";

    private protected override void Configure(
        ModelBuilder model
    ) => ConfigureModel(
        model,
        IsReference
            ? null
            : Storage,
        Database.IsMySql,
        Indexes);

    private protected override async Task SeedAsync(
        GraphBenchmarkContext host,
        CancellationToken cancellationToken
    )
    {
        await BenchmarkSeed.InsertAsync(host, "NodeIndexMaintenanceInstances", [("Id", 7L)], cancellationToken);
        var sql = host.GetService<ISqlGenerationHelper>();
        const string digits = """
            SELECT 0 AS n UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4
            UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9
            """;

        const string? numbers = $"""
            SELECT 1+a.n+10*b.n+100*c.n+1000*d.n+10000*e.n AS n
            FROM ({digits}) a CROSS JOIN ({digits}) b CROSS JOIN ({digits}) c
            CROSS JOIN ({digits}) d CROSS JOIN ({digits}) e
            """;

        var insert = $$"""
            INSERT INTO {{sql.DelimitIdentifier("NodeIndexMaintenanceNodes")}}
                ({{sql.DelimitIdentifier("Id")}},{{sql.DelimitIdentifier("GraphId")}},{{sql.DelimitIdentifier("X")}},
                 {{sql.DelimitIdentifier("Rank")}},{{sql.DelimitIdentifier("Active")}})
            SELECT n,7,n,n,TRUE FROM ({{numbers}}) source_numbers WHERE n <= {0}
            """;

        // WHY: Fixture population precedes activation; one parameterized set insert avoids 100,000 setup round trips.
        await host.Database.ExecuteSqlRawAsync(insert, new object[] { Nodes }, cancellationToken);
    }

    /// <summary>Activates the candidate in the same rental that will execute its one measured Host save.</summary>
    [IterationSetup]
    public void PrepareIteration()
    {
        // WHY: BDN generates an Action for iteration setup, unlike its Task-aware global setup adapter.
        AwaitHelper.GetResult(PrepareAsync(null, CancellationToken.None));
    }

    private async Task PrepareAsync(
        NativeCommandProbe? probe,
        CancellationToken cancellationToken
    )
    {
        _host = CreateHost(probe);

        try
        {
            _transaction = await _host.Database.BeginTransactionAsync(Database.Isolation, cancellationToken);
            var row = await _host
                .Set<MaintenanceNode>()
                .SingleAsync(
                    node => node.Id == Nodes / 2 + 1,
                    cancellationToken);

            if (!IsReference)
            {
                var graph = _host
                    .Graph<MaintenanceGraph>()
                    .InGraph(7L);

                if (Indexes is "Kd" or "Both")
                {
                    using var kd = await graph
                        .KdIndex("spatial")
                        .RefreshAsync(cancellationToken);

                    _oldKd = kd.Generation;
                }

                if (Indexes is "Ordered" or "Both")
                {
                    using var ordered = await graph
                        .OrderedIndex<long>("ordered")
                        .RefreshAsync(cancellationToken);

                    _oldOrdered = ordered.Generation;
                }
            }

            row.X += 0.5;
            row.Rank = -row.Rank;
            row.Active = false;
        }
        catch (Exception primary)
        {
            try
            {
                await CleanupIterationAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    /// <summary>Measures one ordinary EF save over the same source table and changed fields.</summary>
    [Benchmark(Baseline = true)]
    public Task<int> Reference() => SaveAsync(CancellationToken.None);

    /// <summary>Measures the synchronous Host-save path, including current full-generation rebuilds.</summary>
    [Benchmark]
    public Task<int> Candidate() => SaveAsync(CancellationToken.None);

    private async Task<int> SaveAsync(
        CancellationToken cancellationToken
    )
    {
        var host = _host ?? throw new InvalidOperationException("The measured native iteration has not initialized.");
        var saved = IsReference
            ? await host.SaveChangesAsync(cancellationToken)
            : await host.SaveGraphHostChangesAsync(
                host.SaveChangesAsync,
                cancellationToken);

        _saved = true;

        return saved;
    }

    /// <summary>Retires superseded database generations outside measurement and restores the source.</summary>
    [IterationCleanup]
    public void CleanupIteration()
    {
        // WHY: BDN requires a synchronous iteration Action; its own await adapter completes asynchronous cleanup.
        AwaitHelper.GetResult(CleanupIterationAsync());
    }

    private async Task CleanupIterationAsync()
    {
        Exception? failure = null;

        try
        {
            if (_host is { } host
                && _saved
                && !IsReference
                && Storage is GraphNodeIndexStorage.Database)
            {
                var graph = host
                    .Graph<MaintenanceGraph>()
                    .InGraph(7L);

                if (_oldKd is { } kd)
                {
                    await graph
                        .KdIndex("spatial")
                        .RetireAsync(kd, CancellationToken.None);
                }

                if (_oldOrdered is { } ordered)
                {
                    await graph
                        .OrderedIndex<long>("ordered")
                        .RetireAsync(ordered, CancellationToken.None);
                }
            }
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        if (_transaction is { } transaction)
        {
            try
            {
                // WHY: Cleanup is deliberately independent of expired or canceled measurement tokens.
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                failure = failure is null
                    ? cleanup
                    : new AggregateException(failure, cleanup);
            }
        }

        failure = await GraphReadCleanup.CaptureAsync(_transaction, failure);
        failure = await GraphReadCleanup.CaptureAsync(_host, failure);
        _transaction = null;
        _host = null;
        _oldKd = null;
        _oldOrdered = null;
        _saved = false;
        GraphReadCleanup.Throw(failure);
    }
}
