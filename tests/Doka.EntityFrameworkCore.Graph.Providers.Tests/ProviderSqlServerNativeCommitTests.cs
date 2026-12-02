namespace Doka.Graph.Providers.Tests;

/// <summary>Rejects SQL Server graph reads and writes after the Host transaction committed natively.</summary>
public sealed class ProviderSqlServerNativeCommitTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSqlServerNativeCommitTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects only actual SQL Server profiles.</summary>
    public static TheoryData<string> SqlServerTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available SQL Server cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsSqlServer)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>A Host transaction committed on the wire behind its open wrapper rejects reads and writes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlServerTargets))]
    public async Task ShortestAndClearEdgesAsync_HostTransactionCommittedNatively_AreSessionChanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("COMMIT", cancellationToken);

        // Act
        var read = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        var write = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(read)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(write)
                .Reason);
    }
}
