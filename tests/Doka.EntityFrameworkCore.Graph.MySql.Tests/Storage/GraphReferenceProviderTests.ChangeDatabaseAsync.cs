namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    /// <summary>
    /// A warm projection still checks the current native database before accepting stale session facts.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ChangeDatabaseAsync_NativeDatabase_ChangeCannotReuseAWarmConfiguredAddress(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var native = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        await native.ChangeDatabaseAsync("information_schema", cancellationToken);
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, native, captured.Database));

        // Assert
        Assert.Equal(ConnectionState.Open, native.State);
        Assert.Equal("information_schema", native.Database);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
