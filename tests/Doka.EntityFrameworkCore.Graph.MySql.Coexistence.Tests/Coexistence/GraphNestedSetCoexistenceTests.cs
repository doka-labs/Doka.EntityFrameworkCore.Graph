namespace Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests;

/// <summary>Checks native baseline coexistence with the real published NestedSet adapter in both orders.</summary>
public sealed class GraphNestedSetCoexistenceTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses the shared owned-server fixture and the test runner's captured output.</summary>
    public GraphNestedSetCoexistenceTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Pairs both real native registration orders with each explicitly selected MariaDB profile.</summary>
    public static TheoryData<string, bool> RegistrationOrders
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(RegistrationOrders))]
    public async Task Create_BothRegistrationOrders_PreserveNativeTreeSavesAndGraphReads(
        string target,
        bool nestedSetFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var treeId = Guid.NewGuid();
        var root = new CoexistenceTreeNode { Name = "Root" };
        var child = new CoexistenceTreeNode { Name = "Child" };
        Type writerDatabaseType;

        // Act
        await using (var writer = GraphNestedSetCoexistenceContext.Create(database, nestedSetFirst))
        {
            await writer.Database.EnsureCreatedAsync(cancellationToken);
            writerDatabaseType = writer
                .GetService<IDatabase>()
                .GetType();

            var trees = writer.NestedSet<CoexistenceTreeNode>();
            await trees.InsertRootAsync(root, treeId, cancellationToken);
            await trees.InsertChildAsync(child, root.Id, cancellationToken);
            writer.AddRange(SingleEdgeGraphRows());
            await writer.SaveChangesAsync(cancellationToken);
        }

        await using var reader = GraphNestedSetCoexistenceContext.Create(database, nestedSetFirst);
        await using var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var readerDatabaseType = reader
            .GetService<IDatabase>()
            .GetType();

        var persistedTree = await reader
            .NestedSet<CoexistenceTreeNode>()
            .InTree(treeId)
            .Nodes
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        var persistedNodes = await reader
            .Set<NativeNode>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var persistedEdge = await reader
            .Set<NativeEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            })
            .SingleAsync(cancellationToken);

        var graph = reader
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();
        var sourcePresent = await graph.ContainsNodeAsync(11, cancellationToken);
        var targetPresent = await graph.ContainsNodeAsync(22, cancellationToken);
        var missingNode = await graph.ContainsNodeAsync(99, cancellationToken);
        var forward = await graph
            .ReachabilityBetween(11, 22)
            .ExecuteAsync(cancellationToken);

        var reverse = await graph
            .ReachabilityBetween(22, 11)
            .ExecuteAsync(cancellationToken);

        var commands = database.Probe.Commands;
        WriteCoexistenceReport(database, nestedSetFirst, writerDatabaseType, readerDatabaseType, root, child);

        // Assert
        const string expectedDatabase = "Doka.EntityFrameworkCore.NestedSet.Execution.NestedSetRelationalDatabase";

        Assert.Equal(expectedDatabase, writerDatabaseType.FullName);
        Assert.Equal(expectedDatabase, readerDatabaseType.FullName);
        Assert.Equal(typeof(NestedSet<>).Assembly, writerDatabaseType.Assembly);
        Assert.Equal(typeof(NestedSet<>).Assembly, readerDatabaseType.Assembly);
        Assert.True(root.Id > 0);
        Assert.True(child.Id > 0);
        Assert.NotEqual(root.Id, child.Id);
        AssertPersistedTree(persistedTree, treeId, root, child);
        Assert.Equal(new long[] { 11, 22 }, persistedNodes);
        Assert.Equal(7, persistedEdge.GraphId);
        Assert.Equal(11, persistedEdge.FromId);
        Assert.Equal(22, persistedEdge.ToId);
        Assert.True(sourcePresent);
        Assert.True(targetPresent);
        Assert.False(missingNode);
        Assert.True(forward);
        Assert.False(reverse);
        Assert.Contains(commands, command => command.Sql.Contains("NativeEdges", StringComparison.Ordinal));
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(reader.ChangeTracker.Entries());
        Assert.Same(transaction, reader.Database.CurrentTransaction);
    }

    private static object[] SingleEdgeGraphRows() =>
    [
        new NativeGraphInstance { Id = 7 },
        new NativeNode
        {
            GraphId = 7,
            Id = 11,
            Enabled = true,
        },
        new NativeNode
        {
            GraphId = 7,
            Id = 22,
            Enabled = true,
        },
        new NativeEdge
        {
            GraphId = 7,
            FromId = 11,
            ToId = 22,
            Enabled = true,
        },
    ];

    private void WriteCoexistenceReport(
        NativeDatabase database,
        bool nestedSetFirst,
        Type writerDatabaseType,
        Type readerDatabaseType,
        CoexistenceTreeNode root,
        CoexistenceTreeNode child
    )
    {
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Profile = "nestedset-coexistence",
                    RegistrationOrder = nestedSetFirst
                        ? "NestedSetThenGraph"
                        : "GraphThenNestedSet",
                    ConfiguredProvider = "10.7.1",
                    MainGraphProviderSelection = "10.7.1",
                    ConfiguredNestedSet = "10.4.1",
                    ProviderAssembly = AssemblyVersion(typeof(MySqlDbContextOptionsBuilder).Assembly),
                    NestedSetAssembly = AssemblyVersion(typeof(NestedSet<>).Assembly),
                    NestedSetAdapterAssembly = AssemblyVersion(typeof(MySqlNestedSetOptionsBuilderExtensions).Assembly),
                    EfAssembly = AssemblyVersion(typeof(DbContext).Assembly),
                    DriverAssembly = AssemblyVersion(typeof(MySqlConnection).Assembly),
                    database.Target,
                    Server = database.ServerFacts,
                    WriterDatabase = writerDatabaseType.FullName,
                    ReaderDatabase = readerDatabaseType.FullName,
                    RootKey = root.Id,
                    ChildKey = child.Id,
                }));
    }

    private static void AssertPersistedTree(
        IReadOnlyList<CoexistenceTreeNode> persistedTree,
        Guid treeId,
        CoexistenceTreeNode root,
        CoexistenceTreeNode child
    )
    {
        Assert.Collection(
            persistedTree,
            row =>
            {
                Assert.Equal(root.Id, row.Id);
                Assert.Equal(treeId, row.TreeId);
                Assert.Equal("Root", row.Name);
                Assert.Null(row.ParentId);
                Assert.Equal(1L, row.Left);
                Assert.Equal(4L, row.Right);
                Assert.Equal(0, row.Depth);
                Assert.Equal(0L, row.Position);
            },
            row =>
            {
                Assert.Equal(child.Id, row.Id);
                Assert.Equal(treeId, row.TreeId);
                Assert.Equal("Child", row.Name);
                Assert.Equal(root.Id, row.ParentId);
                Assert.Equal(2L, row.Left);
                Assert.Equal(3L, row.Right);
                Assert.Equal(1, row.Depth);
                Assert.Equal(0L, row.Position);
            });
    }

    /// <summary>Reports loaded identities separately from declared packages and server capabilities.</summary>
    private static object AssemblyVersion(
        Assembly assembly
    ) => new
    {
        assembly.GetName()
            .Name,
        Version = assembly
            .GetName()
            .Version
            ?.ToString(),
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion,
    };
}
