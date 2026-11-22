namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphReferenceStoreBindingTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphReferenceStoreBindingTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("Server=localhost;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=Other;")]
    [InlineData("Server=127.0.0.1;Port=3307;Database=GraphReferences;")]
    public void NodeKey_Foreign_StoreReferencesAreRejectedBeforeExposingTheNodeKey(
        string connectionString
    )
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create();
        using var second = GraphReferenceTestContexts.Create(connectionString);
        var local = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var foreign = second
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        var node = new NodeReference<long, long>(foreign, 11);

        // Act
        var error = Assert.Throws<ArgumentException>(() => local.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.NotEqual(local.Reference, foreign);
        Assert.Equal(
            ConnectionState.Closed,
            first.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            second.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void NodeKey_CredentialAndTimeout_ChangesPreserveCompleteReferenceCompatibilityWithoutIo()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create();
        using var second = GraphReferenceTestContexts.Create(
            "Server=127.0.0.1;Database=GraphReferences;UserID=different;Password=private;"
            + "Pooling=false;Connection Timeout=7;");

        var local = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var other = second
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var node = new NodeReference<long, long>(local.Reference, 11);

        // Act
        var actual = other.NodeKey(node);

        // Assert
        Assert.Equal(11, actual);
        Assert.Equal(local.Reference, other.Reference);
        Assert.Equal(
            ConnectionState.Closed,
            first.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            second.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NodeKey_ReconfiguredHost_InvalidatesReferenceAccessAndCheckedKeyExtraction(
        bool extractKey
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var copied = scope.Reference;
        var node = new NodeReference<long, long>(copied, 11);
        context.Database.SetConnectionString("Server=127.0.0.1;Database=Other;UserID=offline;");

        // Act
        var error = extractKey
            ? Record.Exception(() => scope.NodeKey(node))
            : Record.Exception(() => scope.Reference);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(7, copied.Key);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void InGraph_FreshBindingAfterReconfiguration_CapturesTheNewNamespace()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var copied = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        context.Database.SetConnectionString("Server=127.0.0.1;Database=Other;UserID=offline;");

        // Act
        var fresh = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        // Assert
        Assert.NotEqual(copied, fresh);
        Assert.Equal("GraphReferences", copied.Domain!.StoreAddress.Database);
        Assert.Equal("Other", fresh.Domain!.StoreAddress.Database);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public async Task ContainsNodeAsync_ReplacedConnection_IsRejectedBeforeAnyTerminalOpenOrDependentCommand()
    {
        // Arrange
        await using var context = GraphReferenceTestContexts.Create();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        await using var replacement = new MySqlConnection(
            "Server=127.0.0.1;Database=Other;UserID=offline;GuidFormat=Binary16;");

        context.Database.SetDbConnection(replacement);

        // Act
        var error = await Record.ExceptionAsync(() => scope.ContainsNodeAsync(
            11,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Contains(
            "address",
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(ConnectionState.Closed, replacement.State);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_SameDatabaseNewNativeConnectionsAndPoolOptions_PreserveReferenceCompatibility(
        string target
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

        await using var first = database.CreateContext();
        await using var second = database.CreateContext(pooling: true, reset: false);
        var firstScope = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var secondScope = second
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        await first.Database.OpenConnectionAsync(cancellationToken);
        await second.Database.OpenConnectionAsync(cancellationToken);
        var node = new NodeReference<long, long>(firstScope.Reference, 11);
        using var observation = database.Probe.Observe();

        // Act
        var actual = secondScope.NodeKey(node);

        // Assert
        Assert.Equal(11, actual);
        Assert.Equal(firstScope.Reference, secondScope.Reference);
        Assert.NotSame(first.Database.GetDbConnection(), second.Database.GetDbConnection());
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_SeparateOwnedDatabasesWithTheSameDefinitionAndKeys_AreIncompatible(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var secondDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = firstDatabase.CreateContext();
        await using var second = secondDatabase.CreateContext();
        var firstScope = first
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var secondScope = second
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var node = new NodeReference<long, long>(firstScope.Reference, 11);
        using var observation = secondDatabase.Probe.Observe();

        // Act
        var error = Assert.Throws<ArgumentException>(() => secondScope.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.NotEqual(firstScope.Reference, secondScope.Reference);
        Assert.Empty(secondDatabase.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_ChangeDatabaseAfter_CaptureRejectsBeforeDependentGraphWork(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var secondDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = firstDatabase.CreateContext();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var copied = scope.Reference;
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context
            .Database
            .GetDbConnection()
            .ChangeDatabaseAsync(secondDatabase.Name, cancellationToken);

        using var observation = firstDatabase.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => scope.ContainsNodeAsync(11, cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.DoesNotContain(
            firstDatabase.Probe.Commands,
            command =>
                command.Sql.Contains("NativeNodes", StringComparison.Ordinal));

        Assert.Equal(firstDatabase.Name, copied.Domain!.StoreAddress.Database);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_Raw_UseAfterCaptureIsRejectedBeforeDependentGraphWork(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var secondDatabase = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = firstDatabase.CreateContext();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        await context.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Database names are identifiers, so native delimiting rather than value parameters is required.
        var sql = $$"""
            USE {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(secondDatabase.Name)
            }}
            """;

        await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        using var observation = firstDatabase.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => scope.ContainsNodeAsync(11, cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.DoesNotContain(
            firstDatabase.Probe.Commands,
            command =>
                command.Sql.Contains("NativeNodes", StringComparison.Ordinal));

        Assert.Equal(0, firstDatabase.Probe.OpenReaders);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_NativePathOutputs_PreserveTheCompleteDomainAfterContextDisposal(
        string target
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        var context = database.CreateContext();
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var captured = scope.Reference;
        await using var consumer = database.CreateContext();
        var consumerScope = consumer
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var result = await scope
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        // WHY: Close the transaction before disposing its context and proving that returned typed references remain
        // usable independently.
        // ReSharper disable once DisposeOnUsingVariable
        await transaction.DisposeAsync();
        await context.DisposeAsync();
        var key = consumerScope.NodeKey(result.Path!.End);

        // Assert
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(2, key);
        Assert.Equal(captured, path.Start.Graph);
        Assert.Equal(captured, path.End.Graph);
        var step = Assert.Single(path);
        Assert.Equal(captured, step.Edge.Graph);
        Assert.Same(captured.Domain, step.From.Graph.Domain);
        Assert.Same(captured.Domain, step.To.Graph.Domain);
        Assert.Equal(captured, consumerScope.Reference);
    }
}
