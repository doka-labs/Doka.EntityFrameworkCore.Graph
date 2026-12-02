namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    /// <summary>Distinguishes legacy catalog visibility from actual same-session temporary name resolution.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateCommand_NativeCatalogInventory_DoesNotReplaceTheHostNoShadowPrecondition(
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
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (701)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var mariaDb = session.RuntimeFacts.IsMariaDb;
        var legacy = session.RuntimeFacts.VersionText.StartsWith("10.11.", StringComparison.Ordinal);
        var inventory = mariaDb && !legacy;
        List<(string Kind, string? Temporary, string? Engine)> catalog = [];

        // Act
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.GetDbTransaction();
            command.CommandText = $$"""
                SELECT TABLE_TYPE,{{(mariaDb ? "TEMPORARY" : "NULL")}},ENGINE FROM information_schema.TABLES
                WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='NativeGraphs'
                """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                catalog.Add(
                    (reader.GetString(0), reader.IsDBNull(1)
                            ? null
                            : reader.GetString(1),
                        reader.IsDBNull(2)
                            ? null
                            : reader.GetString(2)));
            }
        }

        var resolved = await NativeGraphIdsAsync(context, cancellationToken);
        await using var independent = database.CreateContext();
        await independent.Database.OpenConnectionAsync(cancellationToken);
        var permanent = await NativeGraphIdsAsync(independent, cancellationToken);

        // Assert
        Assert.Equal(s_expectedLong702L, resolved);
        Assert.Equal(s_expectedLong701L, permanent);
        Assert.Contains(
            catalog,
            row => row is { Kind: "BASE TABLE", Engine: "InnoDB" }
                && row.Temporary
                == (mariaDb
                    ? "N"
                    : null));

        Assert.Equal(
            inventory
                ? 1
                : 0,
            catalog.Count(row => row.Temporary is "Y"));

        Assert.Equal(
            inventory
                ? 2
                : 1,
            catalog.Count);

        // WHY: This intentionally violates the Host precondition to observe the native limit.
        // It asserts neither Graph admission nor impossible detection on the legacy profile.
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
