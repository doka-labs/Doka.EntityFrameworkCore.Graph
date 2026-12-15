namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies the actual PostgreSQL settings used by the bounded shared server profile.</summary>
public sealed class ProviderOwnedServerPolicyTests
{
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Uses the assembly-owned server with a separately claimed database.</summary>
    public ProviderOwnedServerPolicyTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects only actual PostgreSQL profiles, whose owned server sets the checked values.</summary>
    public static TheoryData<string> PostgresTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available PostgreSQL cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsPostgres)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>Checks effective native values rather than assuming startup arguments were applied.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ExecuteReaderAsync_PostgreSql_PublishesTheBoundedBufferAndExplicitDeadlineProfile(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandTimeout = 0;
        command.CommandText = """
        SELECT current_setting('shared_buffers'), current_setting('work_mem'),
        current_setting('temp_buffers'), current_setting('maintenance_work_mem'),
        current_setting('max_connections'), current_setting('statement_timeout'),
        current_setting('lock_timeout'), current_setting('idle_in_transaction_session_timeout')
        """;

        // Act
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var present = await reader.ReadAsync(cancellationToken);

        // Assert
        Assert.True(present);
        Assert.Equal("64MB", reader.GetString(0));
        Assert.Equal("1MB", reader.GetString(1));
        Assert.Equal("1MB", reader.GetString(2));
        Assert.Equal("32MB", reader.GetString(3));
        Assert.Equal("128", reader.GetString(4));
        Assert.Equal("0", reader.GetString(5));
        Assert.Equal("0", reader.GetString(6));
        Assert.Equal("0", reader.GetString(7));
    }
}
