namespace Doka.Graph.Providers.Tests;

/// <summary>Consumes genuine temporary and installed node frontiers through public pair terminals.</summary>
public sealed partial class ProviderPairWorksetTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPairWorksetTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected native target with each explicit workspace storage mode.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private async Task<PairWorkset> ArrangeAsync<TContext>(
        GraphTestResources resources,
        string target,
        bool cancelAfterCurrent,
        CancellationToken cancellationToken
    )
        where TContext : PairContext
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var installed = typeof(TContext) == typeof(PairInstalledContext);
        var probe = new PairProbe(database.Target, installed);
        var host = database.CreateContext<TContext>(options =>
        {
            PairContext context = installed
                ? new PairInstalledContext(options, probe)
                : new PairTemporaryContext(options, probe);

            return (TContext)context;
        });

        resources.Own(host);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.AddRange(new PairInstance { Id = 1 }, new PairInstance { Id = 2 });

        foreach (var scope in new[] { 1L, 2L })
        {
            for (var index = 0; index < PairContext.Keys.Length; index++)
            {
                host.Add(
                    new PairNode
                    {
                        Graph = scope,
                        StorageId = index + 1,
                        Key = PairContext.Keys[index],
                    });
            }
        }

        host.AddRange(
            Edge(11, "alpha", "beta"),
            Edge(12, "alpha", "beta"),
            Edge(13, "alpha", "gamma"),
            Edge(14, "beta", "delta"),
            Edge(15, "gamma", "delta"),
            Edge(16, "delta", "alpha"),
            Edge(17, "beta", "beta"));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken));

        var graph = host
            .Graph<PairGraph>()
            .InGraph(1L);

        var aliasExists = await host
            .Set<PairNode>()
            .AnyAsync(row => row.Graph == 1 && row.Key == "ALPHA", cancellationToken);

        var cancellation = resources.OwnSynchronous(CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
        probe.CancelAfterCurrent = cancelAfterCurrent
            ? cancellation
            : null;

        probe.Enabled = true;

        return new PairWorkset(host, probe, transaction, graph, aliasExists, cancellation);
    }

    private static void AssertNativeFrontier(
        PairProbe probe
    )
    {
        Assert.True(probe.CurrentReads > 0);
        Assert.True(probe.ObservedAllRoles);
        Assert.True(probe.ObservedSeed);
    }

    private static void AssertReleased(
        PairWorkset workset,
        long remaining,
        long recovered
    )
    {
        Assert.Equal(0L, remaining);
        Assert.Equal(10L, recovered);
        Assert.Empty(workset.Host.ChangeTracker.Entries());
        Assert.Same(workset.Transaction, workset.Host.Database.CurrentTransaction);
    }

    private static PairEdge Edge(
        long id,
        string from,
        string to
    ) => new()
    {
        Graph = 1,
        Id = id,
        From = from,
        To = to,
    };

    /// <summary>Holds one seeded pair graph whose native frontier the test is about to exercise.</summary>
    private sealed record PairWorkset(
        PairContext Host,
        PairProbe Probe,
        IDbContextTransaction Transaction,
        GraphScope<long, string, long> Graph,
        bool AliasExists,
        CancellationTokenSource Cancellation
    )
    {
        internal Task<long> RemainingAsync(
            CancellationToken cancellationToken
        ) => Probe.CountRemainingAsync(
            Host.Database.GetDbConnection(),
            Transaction.GetDbTransaction(),
            cancellationToken);

        internal Task<long> RecoveredAsync(
            CancellationToken cancellationToken
        ) => Host
            .Set<PairNode>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken: cancellationToken);
    }
}
