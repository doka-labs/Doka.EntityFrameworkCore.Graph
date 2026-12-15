namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the diagnostic root contract for the two native JSON SELECT-plan representations.</summary>
public sealed class GraphNativeExplainFactsTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeExplainFactsTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Requires actual primary SELECT/table metadata and rejects unrelated or absent plan rows.</summary>
    [Theory]
    [InlineData("SIMPLE", "p", true)]
    [InlineData("PRIMARY", "<derived2>", true)]
    [InlineData("SIMPLE", null, false)]
    [InlineData("PRIMARY", "", false)]
    [InlineData("SUBQUERY", "p", false)]
    [InlineData(null, "p", false)]
    public void HasNativeSelectPlan_Tabular_SelectReceiptRequiresNativeKindAndTable(
        string? select,
        string? table,
        bool expected
    )
    {
        // Arrange
        var rows = new[] { new MySqlExplainFacts.SelectPlanRow(select, table) };

        // Act
        var recognized = MySqlExplainFacts.HasNativeSelectPlan(rows);

        // Assert
        Assert.Equal(expected, recognized);
    }

    /// <summary>Restores actual diagnostic configuration when native EXPLAIN itself rejects the query.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadLinearJsonAsync_FailedNativeDiagnostic_PreservesTheOriginalErrorSessionAndHostTransaction(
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

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var connection = context.Database.GetDbConnection();
        var before = await GraphSetLookupTests.RowsAsync(
            context,
            "SHOW SESSION VARIABLES LIKE 'explain_json_format_version'",
            [],
            cancellationToken);

        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "EXPLAIN FORMAT=JSON SELECT __doka_graph_missing_explain_column";

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken));

        var after = await GraphSetLookupTests.RowsAsync(
            context,
            "SHOW SESSION VARIABLES LIKE 'explain_json_format_version'",
            [],
            cancellationToken);

        var transactionActiveAfterFailure = await MySqlTestSessionFacts.ReadTransactionActiveAsync(
            context,
            cancellationToken);

        // Assert
        Assert.Equal(
            1054,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
        Assert.Same(connection, command.Connection);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(transactionActiveAfterFailure);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Accepts the native query-block and explicitly versioned access-path schemas.</summary>
    [Theory]
    [InlineData("{\"query_block\":{\"select_id\":1,\"table\":{\"key\":\"PRIMARY\"}}}")]
    [InlineData(
        """
        {"query_type":"select","json_schema_version":"2.0","query_plan":{"access_type":"index"}}
        """)]
    [InlineData(
        """
        {"query_type":"select","json_schema_version":"2.0",
         "query_plan":{"access_type":"rows_fetched_before_execution"}}
        """)]
    public void HasNativeSelectPlan_Native_SelectPlanRootsAreRecognized(
        string json
    )
    {
        // Arrange
        var plan = json;

        // Act
        var recognized = MySqlExplainFacts.HasNativeSelectPlan(plan);

        // Assert
        Assert.True(recognized);
    }

    /// <summary>Rejects name-only, ambiguous, malformed and unknown-version substitutes for a real plan.</summary>
    [Theory]
    [InlineData("{\"message\":\"query_block\"}")]
    [InlineData("{\"query_block\":[]}")]
    [InlineData("{\"query_block\":{\"select_id\":\"1\"}}")]
    [InlineData("{\"query_plan\":{\"access_type\":\"index\"}}")]
    [InlineData(
        """
        {"query_type":"select","json_schema_version":"3.0","query_plan":{"access_type":"index"}}
        """)]
    [InlineData(
        """
        {"query_type":"update","json_schema_version":"2.0","query_plan":{"access_type":"index"}}
        """)]
    [InlineData(
        """
        {"query_type":"select","json_schema_version":"2.0","query_plan":{},"query_block":{"select_id":1}}
        """)]
    public void HasNativeSelectPlan_UnqualifiedPlanRepresentations_AreRejected(
        string json
    )
    {
        // Arrange
        var plan = json;

        // Act
        var recognized = MySqlExplainFacts.HasNativeSelectPlan(plan);

        // Assert
        Assert.False(recognized);
    }
}
