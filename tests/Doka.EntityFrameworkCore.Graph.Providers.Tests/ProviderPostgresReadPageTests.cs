namespace Doka.Graph.Providers.Tests;

/// <summary>Rejects a PostgreSQL read page whose rows no longer exist when the page is locked.</summary>
public sealed class ProviderPostgresReadPageTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPostgresReadPageTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected PostgreSQL target with a gap inside and at the end of the page.</summary>
    public static TheoryData<string, long, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, long, string>();

            foreach (var target in ProviderTarget
                .Selected()
                .Where(candidate => candidate.IsPostgres))
            {
                cases.Add(target.Alias, 12, "A protected page has an unexpected physical owner.");
                cases.Add(target.Alias, 13, "A selected physical owner vanished before protection.");
            }

            return cases;
        }
    }

    /// <summary>
    /// An edge that disappears between the page read and its lock rejects the write, whether a later edge of the page
    /// still matches or the page only ends early.
    /// </summary>
    /// <param name="target">The PostgreSQL target.</param>
    /// <param name="missing">The edge that disappears.</param>
    /// <param name="reason">The violated page rule.</param>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task ClearEdgesAsync_EdgeVanishedBeforeTheLock_RejectsThePageAndRemovesNothing(
        string target,
        long missing,
        string reason
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var seed = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            seed,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 3),
            ProviderSeed.Edge(13, 3, 4));

        var vanishing = new VanishingEdge(missing);
        await using var host = database.CreateContext<ProviderContext>(options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(vanishing)
                .Options));

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        await transaction.RollbackAsync(cancellationToken);
        var remaining = await seed.Edges.CountAsync(cancellationToken);

        // Assert
        Assert.True(vanishing.Deleted);
        Assert.Contains(
            reason,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(3, remaining);
    }

    /// <summary>Deletes one edge after EF Core has read the first complete page of edges.</summary>
    private sealed class VanishingEdge : DbCommandInterceptor
    {
        private readonly long _edge;

        internal VanishingEdge(
            long edge
        )
        {
            _edge = edge;
        }

        internal bool Deleted { get; private set; }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (Deleted || !command.CommandText.Contains("\"ProviderEdges\"", StringComparison.Ordinal))
            {
                return result;
            }

            Deleted = true;

            // WHY: The connection serves one reader at a time; EF Core closes this completely read one a second time
            // without effect.
            await eventData.DataReader.CloseAsync();

            await using var delete = command.Connection!.CreateCommand();
            delete.Transaction = command.Transaction;

            // WHY: The replica role skips the foreign key triggers, so the edge disappears without its dependent rows.
            // https://www.postgresql.org/docs/current/runtime-config-client.html#GUC-SESSION-REPLICATION-ROLE
            delete.CommandText = $$"""
                SET LOCAL session_replication_role = replica;
                DELETE FROM "ProviderEdges" WHERE "Id" = {{_edge.ToString(CultureInfo.InvariantCulture)}};
                SET LOCAL session_replication_role = origin;
                """;

            await delete.ExecuteNonQueryAsync(CancellationToken.None);

            return result;
        }
    }
}
