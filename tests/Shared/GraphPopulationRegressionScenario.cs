namespace Doka.Graph.Testing;

/// <summary>Exercises exact set coverage, corruption diagnosis and Host rollback through public maintenance.</summary>
internal static class GraphPopulationRegressionScenario
{
    internal static async Task PrepareIncompleteRootAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        await InitializeInstanceAsync(host, cancellationToken);
        host.AddRange(
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 1,
            },
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 2,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var sql = host.GetService<ISqlGenerationHelper>();
        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $$"""
                INSERT INTO {{sql.DelimitIdentifier("ScaleNodes")}}
                    ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}},
                     {{sql.DelimitIdentifier("NodeKind")}})
                VALUES (1, 3, 'excluded')
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();

            // WHY: A coordinated Graph write must reject this invalid endpoint. Native fixture
            // corruption deliberately arranges a physically valid row outside typed participation.
            command.CommandText = $$"""
                INSERT INTO {{sql.DelimitIdentifier("ScaleEdges")}}
                    ({{sql.DelimitIdentifier("GraphId")}}, {{sql.DelimitIdentifier("Id")}},
                     {{sql.DelimitIdentifier("Source")}}, {{sql.DelimitIdentifier("Target")}},
                     {{sql.DelimitIdentifier("Payload")}})
                VALUES (1, 11, 1, 3, 'excluded endpoint')
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        host.ChangeTracker.Clear();
    }

    internal static async Task PrepareAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        await InitializeInstanceAsync(host, cancellationToken);
        host.AddRange(
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 1,
            },
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 2,
            },
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 3,
            },
            new GraphScaleNode
            {
                GraphId = 1,
                Id = 4,
            });

        host.AddRange(
            new GraphScaleEdge
            {
                GraphId = 1,
                Id = 11,
                Source = 1,
                Target = 2,
                Payload = "first",
            },
            new GraphScaleEdge
            {
                GraphId = 1,
                Id = 12,
                Source = 2,
                Target = 3,
                Payload = "second",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task InitializeInstanceAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        // WHY: The native Host-save contract publishes an instance before dependent writers
        // can consume coverage. Its first empty adjacency is created by explicit maintenance.
        host.Add(new GraphScaleInstance { Id = 1 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural()
            .Maintenance()
            .RebuildAsync(cancellationToken);
    }

    internal static async Task CorruptAsync(
        DbContext host,
        bool missing,
        CancellationToken cancellationToken
    )
    {
        var metadata = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ScaleAdjMultiArc");

        var store = StoreObjectIdentifier.Table(
            metadata.GetTableName()!,
            metadata.GetSchema());

        var sql = host.GetService<ISqlGenerationHelper>();
        var address = sql.DelimitIdentifier(store.Name, store.Schema);
        var logical = sql.DelimitIdentifier(metadata.FindProperty("L0")!.GetColumnName(store)!);
        var generation = sql.DelimitIdentifier(metadata.FindProperty("Generation")!.GetColumnName(store)!);
        var active = await ActiveAsync(host, cancellationToken);
        var selected = $$"""{{logical}} = 11 AND {{generation}} = {{active.ToString(CultureInfo.InvariantCulture)}}""";
        string mutation;

        if (missing)
        {
            mutation = $$"""DELETE FROM {{address}} WHERE {{selected}}""";
        }
        else
        {
            // WHY: This fixture declares one native node principal and a direct Int64 key. Its
            // From scalar is both the canonical coordinate and complete non-scope FK witness.
            var from = sql.DelimitIdentifier(metadata.FindProperty("F0")!.GetColumnName(store)!);
            mutation = $$"""UPDATE {{address}} SET {{from}} = 3 WHERE {{selected}}""";
        }

        Assert.Equal(1, await host.Database.ExecuteSqlRawAsync(mutation, cancellationToken));
    }

    internal static async Task<GraphPopulationRepairResult> RepairAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        var before = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var after = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var path = await graph
            .PathsBetween(1L, 3L)
            .ShortestAsync(cancellationToken);

        return new GraphPopulationRepairResult(
            before.IsValid,
            after.IsValid,
            path.Path?.Count,
            await host
                .Set<GraphScaleEdge>()
                .LongCountAsync(cancellationToken));
    }

    internal static async Task<ulong> ActiveAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var metadata = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ScaleAdjScope");

        var store = StoreObjectIdentifier.Table(
            metadata.GetTableName()!,
            metadata.GetSchema());

        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $$"""
            SELECT {{sql.DelimitIdentifier(
                metadata.FindProperty("ActiveGeneration")!
                    .GetColumnName(store)!)}}
            FROM {{sql.DelimitIdentifier(store.Name, store.Schema)}}
            """;

        return Convert.ToUInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }
}

internal sealed record GraphPopulationRepairResult(
    bool BeforeValid,
    bool AfterValid,
    int? Hops,
    long Originals
);
