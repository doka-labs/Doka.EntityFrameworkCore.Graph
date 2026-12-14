namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Exercises a physical edge identity independent of its text or binary scope.</summary>
    public static TheoryData<string, string, string> ScopeCoordinates()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var domain in new[] { "text", "binary" })
            {
                cases.Add(target, domain, "move");
                cases.Add(target, domain, "unchanged");
                cases.Add(target, domain, "immutable");
            }
        }

        return cases;
    }

    /// <summary>Protects both domains when the Host relocates an original or changes only its endpoint.</summary>
    [Theory]
    [MemberData(nameof(ScopeCoordinates))]
    public Task SaveGraphHostChangesAsync_ScopeCoordinate_PreservesBothPublishedGraphs(
        string target,
        string domain,
        string scenario
    ) => domain switch
    {
        "text" => InspectScopeAsync(target, scenario, "alpha", "beta", TestContext.Current.CancellationToken),
        "binary" => InspectScopeAsync<byte[]>(
            target,
            scenario,
            [1, 0],
            [1, 0, 0],
            TestContext.Current.CancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(domain)),
    };

    private async Task InspectScopeAsync<TKey>(
        string target,
        string scenario,
        TKey first,
        TKey second,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureScope<TKey>,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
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

        // Act
        var failure = await Record.ExceptionAsync(() =>
            ChangeScopeAsync(context, edge, first, second, scenario, cancellationToken));

        context.ChangeTracker.Clear();
        var oldPair = await original.CanReachAsync(1, 2, cancellationToken);
        var newPair = await destination.CanReachAsync(1, 2, cancellationToken);
        var changed = await original.CanReachAsync(1, 3, cancellationToken);
        var validation = new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredDerivedStructures };
        var firstReport = await original
            .Maintenance()
            .ValidateAsync(validation, cancellationToken);

        var secondReport = await destination
            .Maintenance()
            .ValidateAsync(validation, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Move_SimpleArc`",
            cancellationToken);

        // Assert
        if (scenario is "immutable")
        {
            Assert.Contains(
                "part of a key",
                Assert.IsType<InvalidOperationException>(failure)
                    .Message,
                StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(scenario is "immutable", oldPair);
        Assert.Equal(scenario is "move", newPair);
        Assert.Equal(scenario is "unchanged", changed);
        Assert.True(firstReport.IsValid);
        Assert.True(secondReport.IsValid);
        Assert.Equal(1, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task ChangeScopeAsync<TKey>(
        NativeContext context,
        ScopedEdge<TKey> edge,
        TKey first,
        TKey second,
        string scenario,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        switch (scenario)
        {
            case "move":
                // WHY: Adjacency adds a scoped alternate witness key even when the primary key is global.
                // EF requires delete and insert in the same Host transaction to change this key.
                context.Remove(edge);
                await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
                edge.GraphId = second;
                context.Add(edge);
                break;
            case "immutable":
                edge.GraphId = second;
                break;
            case "unchanged":
                // WHY: The query materialized a different CLR instance. Equal contents denote the same domain.
                edge.GraphId = first;
                edge.Destination = 3;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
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
