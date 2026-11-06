namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies real native cleanup failures retain evidence before shared container teardown.</summary>
public sealed class GraphFixtureCleanupDiagnosticsTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly-owned server and independently claimed test databases.</summary>
    public GraphFixtureCleanupDiagnosticsTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves real server logs and the actual DROP failure without retrying or hiding it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DatabaseCleanupFailureRetainsContainerLogsBeforeServerTeardown(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, token);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(token);

        // WHY: Removing only this test's uniquely owned database triggers the real cleanup failure branch.
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = "DROP DATABASE "
                + context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(database.Name);

            await command.ExecuteNonQueryAsync(token);
        }

        // Act
        var failure = await Record.ExceptionAsync(async () => await database.DisposeAsync());

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Equal(
            1008,
            Assert.IsType<MySqlException>(Assert.Single(aggregate.InnerExceptions))
                .Number);

        var directory = Assert.IsType<string>(aggregate.Data[NativeCleanupDiagnostics.DirectoryKey]);
        Assert.Contains(directory, aggregate.Message, StringComparison.Ordinal);
        Assert.Equal(target, new DirectoryInfo(directory).Parent!.Parent!.Name);
        var stdout = File.ReadAllText(Path.Combine(directory, "stdout.log"));
        var stderr = File.ReadAllText(Path.Combine(directory, "stderr.log"));
        Assert.NotEmpty(stdout + stderr);
    }
}
