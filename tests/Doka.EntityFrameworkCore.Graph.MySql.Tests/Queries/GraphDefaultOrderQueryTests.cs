namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks mapping default order through public list, stream and Host projection terminals.</summary>
public sealed class GraphDefaultOrderQueryTests
{
    private static readonly string[] s_expectedString2010 = ["20", "10"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The owner of isolated native test databases.</param>
    public GraphDefaultOrderQueryTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the native server profiles selected for this test run.</summary>
    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Checks mapped descending order, hidden identity ties and explicit order replacement.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_PublicList_AppliesMappingDefaultOrderAndKeepsExplicitOrderReplacement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: true,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var nodes = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes;

        using var observation = database.Probe.Observe();

        // Act
        var defaults = await nodes.ToListAsync(cancellationToken);
        var explicitOrder = await nodes
            .OrderByDescending(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 3, 1 }, defaults.Select(node => node.Key));
        Assert.Equal(new long[] { 3, 2, 1 }, explicitOrder.Select(node => node.Key));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks that projected streaming retains mapped descending order and hidden identity ties.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task AsAsyncEnumerable_PublicStream_AppliesMappingDefaultOrderBeforeScalarProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: true,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        var values = new List<long>();
        using var observation = database.Probe.Observe();

        // Act
        await foreach (var value in query
            .AsAsyncEnumerable(cancellationToken)

            // WHY: AsAsyncEnumerable already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            values.Add(value);
        }

        // Assert
        Assert.Equal(new long[] { 2, 3, 1 }, values);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks that a filtered Host join retains hidden default order after projecting only payloads.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_PublicFilteredHostProjection_PreservesMappingDefaultOrder(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: true,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var nodes = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes;

        var host = context
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Id != 3)
            .Select(row => new
            {
                row.Id,
                row.Payload,
            });

        var query = nodes.Join(host, node => node.Key, row => row.Id, (_, row) => row.Payload);
        using var observation = database.Probe.Observe();

        // Act
        var values = await query.ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedString2010, values);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeNode>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(source => source
            .DefaultOrder(order => order.Descending(row => row.Payload))));
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.AddRange(
            new NativeNode
            {
                StorageId = 30,
                GraphId = 7,
                Id = 1,
                Enabled = true,
                Payload = "10",
            },
            new NativeNode
            {
                StorageId = 10,
                GraphId = 7,
                Id = 3,
                Enabled = true,
                Payload = "20",
            },
            new NativeNode
            {
                StorageId = 20,
                GraphId = 7,
                Id = 2,
                Enabled = true,
                Payload = "20",
            },
            new NativeNode
            {
                StorageId = 40,
                GraphId = 7,
                Id = 4,
                Enabled = false,
                Payload = "90",
            });

        await seed.SaveChangesAsync(cancellationToken);
    }
}
