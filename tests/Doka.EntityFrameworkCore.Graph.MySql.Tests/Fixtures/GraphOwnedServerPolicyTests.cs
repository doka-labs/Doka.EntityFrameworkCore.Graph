namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual owned server deadlines and buffers instead of only inspecting builder intent.</summary>
public sealed class GraphOwnedServerPolicyTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly-owned server while keeping this case's schema isolated.</summary>
    public GraphOwnedServerPolicyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves long-running correctness operations and the bounded native buffer profile.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteReaderAsync_OwnedServer_PublishesItsExplicitDeadlineAndBufferProfile(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT @@global.connect_timeout, @@session.innodb_lock_wait_timeout, @@session.lock_wait_timeout,
        @@session.net_read_timeout, @@session.net_write_timeout, @@global.innodb_buffer_pool_size,
        @@global.innodb_log_buffer_size, @@global.max_connections, @@global.table_open_cache,
        @@global.table_definition_cache, @@global.open_files_limit
        """;

        // Act
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var present = await reader.ReadAsync(cancellationToken);

        // Assert
        Assert.True(present);
        Assert.Equal(31_536_000, reader.GetInt64(0));
        Assert.Equal(
            target.StartsWith("mariadb", StringComparison.Ordinal)
                ? 100_000_000
                : 1_073_741_824,
            reader.GetInt64(1));

        Assert.Equal(31_536_000, reader.GetInt64(2));
        Assert.Equal(31_536_000, reader.GetInt64(3));
        Assert.Equal(31_536_000, reader.GetInt64(4));
        Assert.Equal(128L * 1024 * 1024, reader.GetInt64(5));
        Assert.Equal(16L * 1024 * 1024, reader.GetInt64(6));
        Assert.Equal(128, reader.GetInt64(7));
        Assert.Equal(
            target.StartsWith("mariadb", StringComparison.Ordinal)
                ? 256
                : 4000,
            reader.GetInt64(8));

        Assert.Equal(
            target.StartsWith("mariadb", StringComparison.Ordinal)
                ? 400
                : 2000,
            reader.GetInt64(9));

        Assert.Equal(16_384, reader.GetInt64(10));
    }
}
