namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Exercises a physical edge identity independent of its text or binary scope.</summary>
    public static TheoryData<string, string> ScopeDomains()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "text");
            cases.Add(target, "binary");
        }

        return cases;
    }

    /// <summary>Protects both domains when the Host relocates an original into the other scope.</summary>
    [Theory]
    [MemberData(nameof(ScopeDomains))]
    public async Task SaveGraphHostChangesAsync_ScopeCoordinateMove_PublishesThePairInTheNewScope(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await ArrangeScopeAsync(target, domain, cancellationToken);

        // Act
        await scenario.MoveAsync(cancellationToken);
        var state = await scenario.ReadStateAsync(cancellationToken);

        // Assert
        Assert.False(state.OriginalPair);
        Assert.True(state.DestinationPair);
        Assert.False(state.ChangedEndpoint);
        AssertScopesIntact(state);
    }

    /// <summary>Protects both domains when the Host changes only the endpoint inside the same scope.</summary>
    [Theory]
    [MemberData(nameof(ScopeDomains))]
    public async Task SaveGraphHostChangesAsync_EqualScopeCoordinate_KeepsTheEdgeInItsScope(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await ArrangeScopeAsync(target, domain, cancellationToken);

        // Act
        await scenario.ChangeEndpointAsync(cancellationToken);
        var state = await scenario.ReadStateAsync(cancellationToken);

        // Assert
        Assert.False(state.OriginalPair);
        Assert.False(state.DestinationPair);
        Assert.True(state.ChangedEndpoint);
        AssertScopesIntact(state);
    }

    /// <summary>Rejects reassigning a scope coordinate that is part of the edge key and keeps both graphs.</summary>
    [Theory]
    [MemberData(nameof(ScopeDomains))]
    public async Task SaveGraphHostChangesAsync_ReassignedKeyScope_RejectsAndKeepsBothGraphs(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await ArrangeScopeAsync(target, domain, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => scenario.ReassignKeyScopeAsync(cancellationToken));
        var state = await scenario.ReadStateAsync(cancellationToken);

        // Assert
        Assert.Contains(
            "part of a key",
            Assert.IsType<InvalidOperationException>(failure)
                .Message,
            StringComparison.Ordinal);

        Assert.True(state.OriginalPair);
        Assert.False(state.DestinationPair);
        Assert.False(state.ChangedEndpoint);
        AssertScopesIntact(state);
    }

    private static void AssertScopesIntact(
        ScopeState state
    )
    {
        Assert.True(state.OriginalValid);
        Assert.True(state.DestinationValid);
        Assert.Equal(1, state.Arcs);
        Assert.True(state.KeepsHostTransaction);
    }

    private Task<IScopeScenario> ArrangeScopeAsync(
        string target,
        string domain,
        CancellationToken cancellationToken
    ) => domain switch
    {
        "text" => ArrangeScopeAsync(target, "alpha", "beta", cancellationToken),
        "binary" => ArrangeScopeAsync<byte[]>(target, [1, 0], [1, 0, 0], cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(domain)),
    };

    private async Task<IScopeScenario> ArrangeScopeAsync<TKey>(
        string target,
        TKey first,
        TKey second,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureScope<TKey>,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var context = database.CreateContext();
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await SeedScopesAsync(context, first, second, cancellationToken);
        var original = context
            .Graph<ScopedGraph<TKey>>()
            .InGraph(first)
            .Structural();

        var destination = context
            .Graph<ScopedGraph<TKey>>()
            .InGraph(second)
            .Structural();

        await original.RebuildAsync(cancellationToken);
        await destination.RebuildAsync(cancellationToken);

        var edge = await context
            .Set<ScopedEdge<TKey>>()
            .SingleAsync(cancellationToken);

        return new ScopeScenario<TKey>(
            database,
            context,
            transaction,
            original,
            destination,
            edge,
            first,
            second);
    }

    private static async Task SeedScopesAsync<TKey>(
        NativeContext context,
        TKey first,
        TKey second,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        foreach (var domain in new[] { first, second })
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO ScopeInstances (Id) VALUES ({domain});
                INSERT INTO ScopeNodes (GraphId, Id) VALUES ({domain}, 1), ({domain}, 2), ({domain}, 3)
                """,
                cancellationToken);
        }

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO ScopeEdges (Id, GraphId, Origin, Destination) VALUES (10, {first}, 1, 2)",
            cancellationToken);
    }

    private static void ConfigureScope<TKey>(
        ModelBuilder model
    )
        where TKey : notnull
    {
        var storeType = typeof(TKey) == typeof(string)
            ? "varchar(16)"
            : "varbinary(16)";

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var instance = model
            .Entity<ScopedInstance<TKey>>()
            .ToTable("ScopeInstances")
            .UseStorageEngine("InnoDB");

        instance.HasKey(row => row.Id);
        instance
            .Property(row => row.Id)
            .HasColumnType(storeType);

        var node = model
            .Entity<ScopedNode<TKey>>()
            .ToTable("ScopeNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.GraphId)
            .HasColumnType(storeType);

        var edge = model
            .Entity<ScopedEdge<TKey>>()
            .ToTable("ScopeEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edge
            .Property(row => row.GraphId)
            .HasColumnType(storeType);

        model.HasGraph<ScopedGraph<TKey>>(graph =>
        {
            graph
                .IsDirected()
                .Adjacency(storage => storage.ToTables("Move_"));

            graph.Instances<ScopedInstance<TKey>>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<ScopedNode<TKey>>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ScopedEdge<TKey>>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.Origin)
                .HasTarget(row => row.Destination));
        });
    }

    /// <summary>Changes the scope coordinate of one stored edge and reads both published graphs.</summary>
    private interface IScopeScenario : IAsyncDisposable
    {
        Task MoveAsync(
            CancellationToken cancellationToken
        );

        Task ChangeEndpointAsync(
            CancellationToken cancellationToken
        );

        Task ReassignKeyScopeAsync(
            CancellationToken cancellationToken
        );

        Task<ScopeState> ReadStateAsync(
            CancellationToken cancellationToken
        );
    }

    private sealed record ScopeState(
        bool OriginalPair,
        bool DestinationPair,
        bool ChangedEndpoint,
        bool OriginalValid,
        bool DestinationValid,
        long Arcs,
        bool KeepsHostTransaction
    );

    /// <summary>Owns the database, context and transaction of one scope case until the test ends.</summary>
    private sealed class ScopeScenario<TKey> : IScopeScenario
        where TKey : notnull
    {
        private readonly NativeContext _context;
        private readonly NativeDatabase _database;
        private readonly GraphScope<TKey, int, SimpleEdgeKey<int>> _destination;
        private readonly ScopedEdge<TKey> _edge;
        private readonly TKey _first;
        private readonly GraphScope<TKey, int, SimpleEdgeKey<int>> _original;
        private readonly TKey _second;
        private readonly IDbContextTransaction _transaction;

        internal ScopeScenario(
            NativeDatabase database,
            NativeContext context,
            IDbContextTransaction transaction,
            GraphScope<TKey, int, SimpleEdgeKey<int>> original,
            GraphScope<TKey, int, SimpleEdgeKey<int>> destination,
            ScopedEdge<TKey> edge,
            TKey first,
            TKey second
        )
        {
            _database = database;
            _context = context;
            _transaction = transaction;
            _original = original;
            _destination = destination;
            _edge = edge;
            _first = first;
            _second = second;
        }

        public async Task MoveAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: Adjacency adds a scoped alternate witness key even when the primary key is global.
            // EF requires delete and insert in the same Host transaction to change this key.
            _context.Remove(_edge);
            await _context.SaveGraphHostChangesAsync(_context.SaveChangesAsync, cancellationToken);
            _edge.GraphId = _second;
            _context.Add(_edge);
            await _context.SaveGraphHostChangesAsync(_context.SaveChangesAsync, cancellationToken);
        }

        public async Task ChangeEndpointAsync(
            CancellationToken cancellationToken
        )
        {
            // WHY: The query materialized a different CLR instance. Equal contents denote the same domain.
            _edge.GraphId = _first;
            _edge.Destination = 3;
            await _context.SaveGraphHostChangesAsync(_context.SaveChangesAsync, cancellationToken);
        }

        public async Task ReassignKeyScopeAsync(
            CancellationToken cancellationToken
        )
        {
            _edge.GraphId = _second;
            await _context.SaveGraphHostChangesAsync(_context.SaveChangesAsync, cancellationToken);
        }

        public async Task<ScopeState> ReadStateAsync(
            CancellationToken cancellationToken
        )
        {
            _context.ChangeTracker.Clear();
            var originalPair = await _original.CanReachAsync(1, 2, cancellationToken);
            var destinationPair = await _destination.CanReachAsync(1, 2, cancellationToken);
            var changedEndpoint = await _original.CanReachAsync(1, 3, cancellationToken);
            var validation = new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredDerivedStructures };
            var originalReport = await _original
                .Maintenance()
                .ValidateAsync(validation, cancellationToken);

            var destinationReport = await _destination
                .Maintenance()
                .ValidateAsync(validation, cancellationToken);

            var arcs = await MaintenanceFixture.ScalarAsync(
                _context,
                "SELECT COUNT(*) FROM `Move_SimpleArc`",
                cancellationToken);

            return new ScopeState(
                originalPair,
                destinationPair,
                changedEndpoint,
                originalReport.IsValid,
                destinationReport.IsValid,
                arcs,
                ReferenceEquals(_transaction, _context.Database.CurrentTransaction));
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    /// <summary>Identifies independent adjacency generations by text or binary scope.</summary>
    private sealed class ScopedGraph<TKey> : GraphAccess<TKey, int>
        where TKey : notnull;

    /// <summary>Anchors one native graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScopedInstance<TKey> : INativeHostEntity
        where TKey : notnull
    {
        /// <summary>Gets or sets the canonical scope coordinate.</summary>
        public TKey Id { get; set; } = default!;
    }

    /// <summary>Reuses local numeric identities in each scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScopedNode<TKey> : INativeHostEntity
        where TKey : notnull
    {
        /// <summary>Gets or sets the scope component of the node identity.</summary>
        public TKey GraphId { get; set; } = default!;

        /// <summary>Gets or sets the local identity within the scope.</summary>
        public int Id { get; set; }
    }

    /// <summary>Keeps the physical row identity independent of the graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScopedEdge<TKey> : INativeHostEntity
        where TKey : notnull
    {
        /// <summary>Gets or sets the global physical edge locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the scope component of the alternate witness key.</summary>
        public TKey GraphId { get; set; } = default!;

        /// <summary>Gets or sets the local source node identity.</summary>
        public int Origin { get; set; }

        /// <summary>Gets or sets the local target node identity.</summary>
        public int Destination { get; set; }
    }
}
