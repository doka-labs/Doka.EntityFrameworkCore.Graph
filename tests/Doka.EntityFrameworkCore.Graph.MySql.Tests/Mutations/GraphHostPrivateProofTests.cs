namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Holds a coordinated Host save to the private proofs of the edges it inserts.</summary>
public sealed class GraphHostPrivateProofTests
{
    private const string Instance = "main";
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostPrivateProofTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>
    /// Many edges of a plain layout saved with their direct changes must still receive their proofs, so Graph can
    /// write them after the save.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_ManyAddedEdges_InitializesTheirPrivateProofs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        host.AddRange(
            Enumerable
                .Range(1, 10)
                .Select(index => new Link
                {
                    InstanceId = Instance,
                    Source = "n00",
                    Target = NodeKey(index),
                }));

        // Act
        await host
            .Graph<LinkGraph>()
            .InGraph(Instance)
            .Structural()
            .Mutations()
            .WithDirectChanges()
            .SaveChangesAsync(host.SaveChangesAsync, static (_, _) => Task.CompletedTask, cancellationToken);

        host.ChangeTracker.Clear();
        var proofs = await host
            .Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM LinkProofs")
            .SingleAsync(cancellationToken);

        var removal = await host
            .Graph<LinkGraph>()
            .InGraph(Instance)
            .Structural()
            .Mutations()
            .Edge("n00", NodeKey(10))
            .RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(10, proofs);
        Assert.Equal(GraphRemoveOutcome.Removed, removal.Outcome);
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        host.Add(new Scope { Id = Instance });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);

        // WHY: A new instance stays uninitialized until its explicit rebuild, as on every provider with adjacency.
        var maintenance = host
            .Graph<LinkGraph>()
            .InGraph(Instance)
            .Structural()
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);
        host.AddRange(
            Enumerable
                .Range(0, 12)
                .Select(index => new Item
                {
                    InstanceId = Instance,
                    Key = NodeKey(index),
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static string NodeKey(
        int index
    ) => "n" + index.ToString("D2", CultureInfo.InvariantCulture);

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Scope>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Item>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.InstanceId,
                row.Key,
            });

        model
            .Entity<Link>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.InstanceId,
                row.Source,
                row.Target,
            });

        foreach (var property in model
            .Model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetProperties()))
        {
            property.SetMaxLength(16);
            property.SetCollation("utf8mb4_bin");
        }

        model.HasGraph<LinkGraph>(graph =>
        {
            graph
                .HasIdentity("test.host.private-proofs")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Scope>(role => role.HasGraphKey(row => row.Id));
            graph.Nodes<Item>(role => role
                .HasGraphKey(row => row.InstanceId)
                .HasNodeKey(row => row.Key));

            graph.Edges<Link>(role => role
                .HasGraphKey(row => row.InstanceId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("LinkProofs")));

            graph.Adjacency(storage => storage.ToTables("LinkAdj"));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LinkGraph : GraphAccess<string, string>;

    private sealed class Scope
    {
        public required string Id { get; init; }
    }

    private sealed class Item
    {
        public required string InstanceId { get; init; }
        public required string Key { get; init; }
    }

    private sealed class Link
    {
        public required string InstanceId { get; init; }
        public required string Source { get; init; }
        public required string Target { get; init; }
    }
}
