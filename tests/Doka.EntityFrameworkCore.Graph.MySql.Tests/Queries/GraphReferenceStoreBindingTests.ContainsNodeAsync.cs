namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceStoreBindingTests
{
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
}
