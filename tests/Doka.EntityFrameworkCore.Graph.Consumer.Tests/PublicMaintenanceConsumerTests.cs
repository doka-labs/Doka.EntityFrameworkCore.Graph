namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes maintenance and recovery entirely through the public Host-owned contracts.</summary>
public sealed partial class PublicMaintenanceConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicMaintenanceConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static GraphScope<long, long, long> Scope(
        MaintenanceContext host
    ) => host
        .Graph<MaintenanceGraph>()
        .InGraph(1L)
        .Structural();

    private static async Task InitializeAsync(
        ConsumerDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Establish complete empty adjacency before its protected Host save. Seeding then
        // uses the same public coordinator and transaction required by later Host mutations.
        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Nodes.AddRange(
            new MaintenanceNode { Id = 1 },
            new MaintenanceNode { Id = 2 },
            new MaintenanceNode { Id = 3 });

        host.Edges.AddRange(
            new MaintenanceEdge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            },
            new MaintenanceEdge
            {
                Id = 12,
                Source = 2,
                Target = 3,
            });

        host.Markers.Add(new MaintenanceMarker { Id = 1 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task RunHostPhaseAsync(
        ConsumerDatabase database,
        GraphRebuildPhase<long, long, long> phase,
        List<GraphRebuildPhaseKind> phases,
        List<bool> retainedTransactions,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction =
            await host.Database.BeginTransactionAsync(phase.RequiredIsolation, cancellationToken);

        await phase.ExecuteAsync(Scope(host), cancellationToken);
        retainedTransactions.Add(
            ReferenceEquals(transaction, host.Database.CurrentTransaction)
            && transaction.GetDbTransaction()
                .Connection is not null);

        // WHY: Successful native phase execution does not own the Host commit. The consumer
        // explicitly completes it before the outer operation verifies the committed transition.
        await transaction.CommitAsync(cancellationToken);
        phases.Add(phase.Kind);
    }

    private static async Task<long[]> ReadReachabilityAsync(
        ConsumerDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var nodes = await Scope(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        return nodes
            .Order()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Declares a public consumer graph with named long identities and online adjacency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceGraph : GraphAccess<long, long, long>;

    /// <summary>Represents one explicitly identified authoritative node.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceNode
    {
        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Represents one independently identified directed original.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceEdge
    {
        /// <summary>Gets or sets the canonical edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long Target { get; set; }
    }

    /// <summary>Represents ordinary Host state outside the graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MaintenanceMarker
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an unsaved consumer value.</summary>
        public int Value { get; set; }
    }
}
