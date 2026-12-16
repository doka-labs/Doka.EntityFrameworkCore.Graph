namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks how a reachability delta captures the old view of a whole graph instance.</summary>
public sealed class GraphOldViewCaptureTests
{
    // WHY: More than two scan windows of 128 frontier rows, so one window in the middle holds no edge.
    private const int Members = 300;

    private readonly GraphDatabaseFixture _fixture;

    public GraphOldViewCaptureTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    // WHY: The bridge joins the first and the last scan window; every origin before it reaches every member after it.
    private static IReadOnlyList<(string Source, string Target)> ExpectedAdded =>
    [
        (Key(0), Key(Members - 2)),
        (Key(0), Key(Members - 1)),
        (Key(1), Key(Members - 2)),
        (Key(1), Key(Members - 1)),
    ];

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_NodeKeyUniqueAcrossGraphs_CapturesFactsInOneStatement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, NodeKeyShape.NodeKey, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var (added, removed) = await ConnectAsync(host, cancellationToken);

        // Assert
        Assert.Equal(ExpectedAdded, added);
        Assert.Empty(removed);
        Assert.Contains(database.Probe.Commands, command => IsFactCapture(command.Sql));
        Assert.DoesNotContain(database.Probe.Commands, command => IsFrontierPage(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_SurrogateNodeKey_ScansFrontierWithoutFactCapture(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, NodeKeyShape.Surrogate, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var (added, removed) = await ConnectAsync(host, cancellationToken);

        // Assert
        Assert.Equal(ExpectedAdded, added);
        Assert.Empty(removed);
        Assert.DoesNotContain(database.Probe.Commands, command => IsFactCapture(command.Sql));
        Assert.Contains(database.Probe.Commands, command => IsFrontierPage(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_FrontierBeyondOneWindow_BoundsEveryFrontierPage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, NodeKeyShape.Surrogate, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await ConnectAsync(host, cancellationToken);

        // Assert
        var pages = database
            .Probe
            .Commands
            .Where(command => IsFrontierPage(command.Sql))
            .ToArray();

        Assert.NotEmpty(pages);
        Assert.All(pages, page => Assert.Contains("`Sequence` <=", page.Sql, StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_RemovedBridge_ReportsRemovedPairsAcrossWindows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, NodeKeyShape.Surrogate, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, cancellationToken);
        await ConnectAsync(host, cancellationToken);

        // Act
        var (added, removed) = await DisconnectAsync(host, cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal(ExpectedAdded, removed);
    }

    private static bool IsFactCapture(
        string sql
    ) => sql.Contains("`Broken` TINYINT NOT NULL", StringComparison.Ordinal);

    // WHY: Only the generic scan orders a page of edges by the sequence of its frontier row.
    private static bool IsFrontierPage(
        string sql
    ) => sql.Contains("`Link`", StringComparison.Ordinal)
        && sql.Contains(".`Sequence`, ", StringComparison.Ordinal)
        && sql.Contains("LIMIT", StringComparison.Ordinal);

    private Task<NativeDatabase> CreateAsync(
        string target,
        NodeKeyShape shape,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(
        target,
        model => Configure(model, shape),
        hostFilters: false,
        accessRuleFilter: false,
        cancellationToken: cancellationToken);

    private static string Key(
        int index
    ) => "member" + index.ToString(CultureInfo.InvariantCulture);

    private static async Task PrepareAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        host.Add(new Inventory { Id = "inventory" });
        host.AddRange(
            Enumerable
                .Range(0, Members)
                .Select(index => new Member { Id = Key(index) }));

        host.Add(
            new Link
            {
                Source = Key(0),
                Target = Key(1),
            });

        host.Add(
            new Link
            {
                Source = Key(Members - 2),
                Target = Key(Members - 1),
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static Task<(IReadOnlyList<(string, string)> Added, IReadOnlyList<(string, string)> Removed)> ConnectAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => DeltaAsync(
        host,
        () => host.Add(
            new Link
            {
                Source = Key(1),
                Target = Key(Members - 2),
            }),
        cancellationToken);

    private static Task<(IReadOnlyList<(string, string)> Added, IReadOnlyList<(string, string)> Removed)>
        DisconnectAsync(
            NativeContext host,
            CancellationToken cancellationToken
        ) => DeltaAsync(
        host,
        () => host.Remove(
            new Link
            {
                Source = Key(1),
                Target = Key(Members - 2),
            }),
        cancellationToken);

    private static async Task<(IReadOnlyList<(string, string)> Added, IReadOnlyList<(string, string)> Removed)>
        DeltaAsync(
            NativeContext host,
            Action change,
            CancellationToken cancellationToken
        )
    {
        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural();

        List<(string, string)> added = [];
        List<(string, string)> removed = [];

        await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (_, writeToken) =>
                {
                    change();
                    await host.SaveChangesAsync(writeToken);
                },
                async (effects, readToken) =>
                {
                    added = (await effects.Reachability!.Added.ToListAsync(readToken))
                        .Select(pair => (pair.Source.Key, pair.Target.Key))
                        .Order()
                        .ToList();

                    removed = (await effects.Reachability.Removed.ToListAsync(readToken))
                        .Select(pair => (pair.Source.Key, pair.Target.Key))
                        .Order()
                        .ToList();
                },
                cancellationToken);

        host.ChangeTracker.Clear();

        return (added, removed);
    }

    private static void Configure(
        ModelBuilder model,
        NodeKeyShape shape
    )
    {
        model
            .Entity<Inventory>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        var member = model
            .Entity<Member>()
            .UseStorageEngine("InnoDB");

        if (shape is NodeKeyShape.NodeKey)
        {
            member.HasKey(row => row.Id);
            member.Ignore(row => row.Number);
        }
        else
        {
            member.HasKey(row => row.Number);
            member
                .Property(row => row.Id)
                .IsRequired();

            member
                .Property(row => row.Inventory)
                .IsRequired();

            member
                .HasIndex(row => row.Id)
                .IsUnique();
        }

        model
            .Entity<Link>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Inventory,
                row.Source,
                row.Target,
            });

        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity
                .GetProperties()
                .Where(property => property.ClrType == typeof(string)))
            {
                property.SetMaxLength(64);
                property.SetCollation("utf8mb4_unicode_ci");
            }
        }

        model.HasGraph<Membership>(graph =>
        {
            graph
                .HasIdentity("test.old.view.capture")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Inventory>(role => role.HasGraphKey(row => row.Id));
            graph.Nodes<Member>(role => role
                .HasGraphKey(row => row.Inventory)
                .HasNodeKey(row => row.Id));

            graph.Edges<Link>(role => role
                .HasGraphKey(row => row.Inventory)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });
    }

    private enum NodeKeyShape
    {
        NodeKey,
        Surrogate,
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Membership : GraphAccess<string, string>;

    private sealed class Inventory
    {
        public required string Id { get; init; }
    }

    private sealed class Member
    {
        public long Number { get; init; }

        // WHY: EF derives the Inventory column from this name.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public string Inventory { get; init; } = "inventory";

        public required string Id { get; init; }
    }

    private sealed class Link
    {
        // WHY: EF derives the Inventory column from this name.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public string Inventory { get; init; } = "inventory";
        public required string Source { get; init; }
        public required string Target { get; init; }
    }
}
