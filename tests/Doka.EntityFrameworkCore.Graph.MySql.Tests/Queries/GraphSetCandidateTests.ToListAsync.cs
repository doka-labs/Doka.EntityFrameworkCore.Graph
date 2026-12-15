namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(IdentityCases))]
    public async Task ToListAsync_CompositeNativeOrigins_KeepScopeTypeCollationAndInstalledOwnership(
        string target,
        bool candidate,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureCollatedModel(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        AddFixtureRows(host);
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms = new GraphAlgorithmOptions
                    {
                        ExistentialStrategy = candidate
                            ? GraphExistentialStrategy.CommonReverse
                            : GraphExistentialStrategy.PairRelation,
                    },
                });

        var pairs = scope
            .ConnectionsFrom(node => node.Key.Kind < 9)
            .Where(pair => pair.Target.Key.Kind == 9
                && (pair.Target.Key.Local == "ALPHA"
                    || pair.Target.Key.Local == "BETA"
                    || pair.Target.Key.Local == "GAMMA"));

        // Act
        var origins = await scope
            .Nodes
            .WhereExists(
                pairs,
                (node, pair) => node.Key.Kind == pair.Source.Key.Kind && node.Key.Local == pair.Source.Key.Local)
            .Select(node => node.Key.Kind)
            .ToListAsync(cancellationToken);

        var empty = await host
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(2, 7))
            .Structural()
            .ConnectionsFrom(_ => true)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedInt12, origins.Order());
        Assert.Equal(0L, empty);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void ConfigureCollatedModel(
        ModelBuilder model,
        bool installed
    )
    {
        NativeGraphDefinitions.ConfigureComposite(model);
        model
            .Entity<NativeCompositeNode>()
            .Property(row => row.Local)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.FromLocal)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<NativeCompositeEdge>()
            .Property(row => row.ToLocal)
            .UseCollation("utf8mb4_unicode_ci");

        if (installed)
        {
            model.HasGraph<NativeCompositeGraph>(graph => graph.UseInstalledWorksets("CandidateSet"));
        }
    }

    private static void AddFixtureRows(
        NativeContext host
    )
    {
        foreach (var tenant in new long[] { 1, 2 })
        {
            host.Add(
                new NativeCompositeInstance
                {
                    Tenant = tenant,
                    Graph = 7,
                });

            foreach (var key in new[]
                {
                    new NativeNodeKey(1, "member"),
                    new NativeNodeKey(2, "member"),
                    new NativeNodeKey(9, "Alpha"),
                    new NativeNodeKey(9, "Beta"),
                    new NativeNodeKey(9, "Gamma"),
                })
            {
                host.Add(
                    new NativeCompositeNode
                    {
                        Tenant = tenant,
                        Graph = 7,
                        Kind = key.Kind,
                        Local = key.Local,
                    });
            }
        }

        foreach (var edge in new[]
            {
                (1, "member", 2, "member"),
                (2, "member", 9, "Alpha"),
                (1, "member", 9, "Beta"),
                (2, "member", 9, "Gamma"),
            })
        {
            host.Add(
                new NativeCompositeEdge
                {
                    Tenant = 1,
                    Graph = 7,
                    FromKind = edge.Item1,
                    FromLocal = edge.Item2,
                    ToKind = edge.Item3,
                    ToLocal = edge.Item4,
                });
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_NativeCommon_ReverseExistenceMatchesPairReferenceWithOutputAndHostFilters(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 4)
            .Where(pair => pair.Target.Key == 4);

        var source = scope.Host(
            host
                .Set<NativeNode>()
                .AsNoTracking()
                .Where(node => node.GraphId == 7));

        // Act
        var origins = await source
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var output = await scope
            .Nodes
            .WhereExists(pairs, (node, pair) => node.Key == pair.Source.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var directFallback = await source
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key && pair.IsDirect)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2, 3 }, origins.Order());
        Assert.Equal(origins.Order(), output.Order());
        Assert.Equal(2L, Assert.Single(directFallback));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
