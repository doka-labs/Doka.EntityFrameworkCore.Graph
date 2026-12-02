namespace Doka.Graph.Providers.Tests;

/// <summary>Proves native observation includes EF and direct ADO without crossing connection ownership.</summary>
public sealed class ProviderNativeCommandProbeTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderNativeCommandProbeTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Counts real DDL, write, read and cleanup operations beyond the EF interceptor surface.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteSqlRawAsync_NativeProbe_ObservesEfAndDirectAdoIncludingCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var host = database.CreateContext(sharedConnection: probe.Connection);
        var initial = probe.Capture();

        // Act
        await host.Database.ExecuteSqlRawAsync("SELECT 17", cancellationToken);
        var ef = probe
            .Capture()
            .Since(initial);

        var directStart = probe.Capture();
        await ExecuteAsync(probe.Connection, "CREATE TABLE probe_owned (value INTEGER)", cancellationToken);
        await ExecuteAsync(probe.Connection, "INSERT INTO probe_owned (value) VALUES (23)", cancellationToken);
        await using var command = probe.Connection.CreateCommand();
        command.CommandText = "SELECT value FROM probe_owned";
        var value = await command.ExecuteScalarAsync(cancellationToken);
        await ExecuteAsync(probe.Connection, "DROP TABLE probe_owned", cancellationToken);
        var direct = probe
            .Capture()
            .Since(directStart);

        // Assert
        Assert.Equal(23, Convert.ToInt32(value, CultureInfo.InvariantCulture));

        // WHY: Positive controls test observer coverage, not a machine-dependent performance threshold.
        Assert.True(ef.Starts > 0);
        Assert.Equal(4, direct.Starts);

        if (database.Target.IsSqlServer)
        {
            Assert.Equal("sqlclient-command-execution", direct.Granularity);
            Assert.Null(direct.Stops);
            Assert.Null(direct.ProtocolBytesWritten);
            Assert.Null(direct.Statements);
        }
        else if (database.Target.IsSqlite)
        {
            Assert.Null(direct.Stops);
            Assert.Null(direct.ProtocolBytesWritten);
            Assert.Equal(new ProviderNativeCommandProbe.StatementKinds(1, 1, 1, 1, 0), direct.Statements);
        }
        else
        {
            Assert.Equal(direct.Starts, direct.Stops);
            Assert.Equal(0, direct.Failures);
            Assert.True(direct.ProtocolBytesWritten > 0);
            Assert.True(direct.ProtocolBytesRead > 0);
            Assert.Null(direct.Statements);
        }
    }

    /// <summary>
    /// Rejects activity from another native handle/data source and observes nothing after detachment.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_NativeProbe_IgnoresOtherConnectionsAndDetachedActivity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var owner = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        await using var unrelated = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var before = owner.Capture();
        var unrelatedBefore = unrelated.Capture();

        // Act
        await ExecuteAsync(unrelated.Connection, "SELECT 1", cancellationToken);
        var afterUnrelated = owner.Capture();
        var other = unrelated
            .Capture()
            .Since(unrelatedBefore);

        owner.Detach();
        var detached = owner.Capture();
        await ExecuteAsync(owner.Connection, "SELECT 2", cancellationToken);
        var afterDetached = owner.Capture();

        // Assert
        Assert.Equal(before, afterUnrelated);
        Assert.Equal(detached, afterDetached);

        Assert.Equal(1, other.Starts);
    }

    /// <summary>Distinguishes a stopped failed PostgreSQL command from a successful completion.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_NativeProbe_RetainsFailureSemanticsAndConnectionRemainsUsable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var before = probe.Capture();

        // Act
        var failure = await Assert.ThrowsAnyAsync<DbException>(() => ExecuteAsync(
            probe.Connection,
            "SELECT missing_probe_column FROM missing_probe_table",
            cancellationToken));

        var failed = probe
            .Capture()
            .Since(before);

        var recoveryStart = probe.Capture();
        await ExecuteAsync(probe.Connection, "SELECT 1", cancellationToken);
        var recovered = probe
            .Capture()
            .Since(recoveryStart);

        // Assert
        Assert.NotNull(failure);

        if (database.Target.IsPostgres)
        {
            Assert.Equal(1, failed.Starts);
            Assert.Equal(1, failed.Stops);
            Assert.Equal(1, failed.Failures);
            Assert.Equal(1, recovered.Starts);
            Assert.Equal(1, recovered.Stops);
            Assert.Equal(0, recovered.Failures);
        }
        else if (database.Target.IsSqlite)
        {
            // WHY: SQLite can reject preparation before trace starts; successful completion is unobservable here.
            Assert.Null(failed.Stops);
            Assert.Null(failed.Failures);
            Assert.Equal(1, recovered.Starts);
        }
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
