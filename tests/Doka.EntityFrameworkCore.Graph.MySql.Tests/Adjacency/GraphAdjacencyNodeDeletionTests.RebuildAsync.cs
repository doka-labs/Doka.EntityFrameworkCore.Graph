namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyNodeDeletionTests
{
    /// <summary>Each selected MySQL target whose foreign keys default to the SQL layer.</summary>
    public static TheoryData<string> SqlLayerForeignKeyTargets
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var target in MariaDbTarget.Selected())
            {
                if (target.HasSqlLayerForeignKeys)
                {
                    data.Add(target.Alias);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// Without InnoDB foreign key handling, adjacency is rejected before any graph read or write touches its tables.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task RebuildAsync_SqlLayerForeignKeys_RejectsAdjacencyBeforeReadsAndWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget.Resolve(target);
        await using var server = await MariaDbGraphServer.StartAsync(native, false, cancellationToken);
        var name = "dg_native_"
            + Guid
                .NewGuid()
                .ToString("N");

        await using (var connection = await server.OpenAdministrationAsync(cancellationToken))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $$"""
                CREATE DATABASE `{{name}}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<CascadeContext>()
            .UseMySql(
                server.ConnectionString(name, pooling: false, reset: true),
                native.NativeVersion,
                provider => provider.UseGraphs())
            .Options;

        await using var host = new CascadeContext(options);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var read = await Record.ExceptionAsync(async () => await Scope<CascadeGraph>(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken));

        var rebuild = await Record.ExceptionAsync(() => host.RebuildAsync(cancellationToken));
        var generations = await CountAsync(host, "CascadeAdjacencyGeneration", cancellationToken);

        // Assert
        foreach (var failure in new[] { read, rebuild })
        {
            var rejection = Assert.IsType<GraphQueryException>(failure);
            Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);
            Assert.Contains("innodb_native_foreign_keys=ON", rejection.Message, StringComparison.Ordinal);
        }

        Assert.Equal(0L, generations);
    }
}
