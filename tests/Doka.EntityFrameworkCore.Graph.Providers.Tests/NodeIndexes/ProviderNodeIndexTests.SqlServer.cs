namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexTests
{
    /// <summary>Compiles genuine SQL Server storage DDL without claiming an unavailable native ARM execution.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenerateCreateScript_SqlServerIndexModel_ProducesDdlWithoutOpeningAConnection(
        bool synchronous
    )
    {
        // Arrange
        var guard = new ConnectionGuard();
        var options = new DbContextOptionsBuilder<IndexContext>()
            .UseSqlServer(
                "Server=not-opened;Database=graph_index_model;Integrated Security=True;"
                + "TrustServerCertificate=True",
                native => native.UseGraphs())
            .AddInterceptors(guard)
            .Options;

        using IndexContext host = synchronous
            ? new DatabaseSynchronousContext(options)
            : new DatabaseFixedContext(options);

        // Act
        var ddl = host.Database.GenerateCreateScript();
        var ownerTables = host
            .Model
            .GetEntityTypes()
            .Count(entity => entity.FindProperty("IndexSlot") is not null);

        // Assert
        Assert.Contains("CREATE TABLE", ddl, StringComparison.Ordinal);
        Assert.Contains("[IndexSlot]", ddl, StringComparison.Ordinal);
        Assert.Contains("[NodeRank]", ddl, StringComparison.Ordinal);
        Assert.Contains("[MinimumNodeRank]", ddl, StringComparison.Ordinal);
        Assert.True(ownerTables >= 2);
        Assert.Equal(0, guard.OpenAttempts);
    }

    private sealed class ConnectionGuard : DbConnectionInterceptor
    {
        internal int OpenAttempts { get; private set; }

        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            OpenAttempts++;

            throw new InvalidOperationException("An offline SQL Server model probe opened a native connection.");
        }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            OpenAttempts++;

            throw new InvalidOperationException("An offline SQL Server model probe opened a native connection.");
        }
    }
}
