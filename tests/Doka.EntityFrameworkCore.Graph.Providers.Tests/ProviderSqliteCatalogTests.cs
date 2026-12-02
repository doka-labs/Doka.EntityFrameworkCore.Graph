namespace Doka.Graph.Providers.Tests;

/// <summary>Requires each consumed SQLite source to resolve to one ordinary main table.</summary>
public sealed class ProviderSqliteCatalogTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSqliteCatalogTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>An ordinary main table qualifies the read view.</summary>
    [Fact]
    public async Task ShortestAsync_OrdinaryMainTables_AreQualified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync("sqlite", cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.NotNull(path);
    }

    /// <summary>A temporary shadow, a view or a missing relation under the edge table name is rejected.</summary>
    [Theory]
    [InlineData("temp-shadow")]
    [InlineData("view")]
    [InlineData("missing")]
    public async Task ShortestAsync_EdgeRelationIsNoOrdinaryMainTable_IsRejected(
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync("sqlite", cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var table = host.Model.FindEntityType(typeof(ProviderEdge))!.GetTableName()!;
        var quoted = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table);

        var moved = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table + "Moved");

        // WHY: Legacy rename keeps foreign keys that name the edge table unchanged, so the drift stays local.
        var statements = drift switch
        {
            "temp-shadow" => $$"""CREATE TEMP TABLE {{quoted}} ("Id" INTEGER)""",
            "view" => $$"""
                PRAGMA legacy_alter_table = ON;
                ALTER TABLE {{quoted}} RENAME TO {{moved}};
                CREATE VIEW {{quoted}} AS SELECT * FROM {{moved}}
                """,
            _ => $$"""
                PRAGMA legacy_alter_table = ON;
                ALTER TABLE {{quoted}} RENAME TO {{moved}}
                """,
        };

        await host.Database.ExecuteSqlRawAsync(statements, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
        Assert.Contains("ordinary main table", rejection.Message, StringComparison.Ordinal);
    }
}
