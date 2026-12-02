namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceStoreBindingTests
{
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
}
