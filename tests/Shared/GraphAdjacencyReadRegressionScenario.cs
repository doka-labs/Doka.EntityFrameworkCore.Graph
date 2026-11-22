namespace Doka.Graph.Testing;

/// <summary>Checks complete original ownership independently of a matching named arc key.</summary>
internal static class GraphAdjacencyReadRegressionScenario
{
    internal static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<GraphScaleInstance>()
            .ToTable("OwnerWitnessInstances")
            .HasKey(row => row.Id);

        model
            .Entity<GraphScaleInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<GraphScaleNode>()
            .ToTable("OwnerWitnessNodes")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<GraphScaleNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<GraphOwnerWitnessOriginal>()
            .ToTable("OwnerWitnessOriginals")
            .HasKey(row => row.StorageId);

        model
            .Entity<GraphOwnerWitnessOriginal>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<GraphOwnerWitnessAccess>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<GraphScaleInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<GraphScaleNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<GraphOwnerWitnessOriginal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .WhereSource(row => row.Enabled));

            graph.Adjacency(storage => storage.ToTables("OwnerWitnessAdj"));
        });
    }

    /// <summary>Uses the explicit instance-first initialization contract and public coordinated persistence.</summary>
    internal static async Task<long[]> PrepareAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var graph = host
            .Graph<GraphOwnerWitnessAccess>()
            .InGraph(1L)
            .Structural();

        host.Add(new GraphScaleInstance { Id = 1 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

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
            });

        host.AddRange(
            new GraphOwnerWitnessOriginal
            {
                StorageId = 101,
                GraphId = 1,
                LogicalId = 11,
                Source = 1,
                Target = 2,
            },
            new GraphOwnerWitnessOriginal
            {
                StorageId = 102,
                GraphId = 1,
                LogicalId = 12,
                Source = 2,
                Target = 3,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var before = await graph
            .IncomingNeighborsOf(2L)
            .ToListAsync(cancellationToken);

        return before
            .Select(row => row.Key)
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Retains every coordinate while withdrawing original11 from its authoritative source.</summary>
    internal static async Task<GraphOwnerWitnessResult> CorruptAndReadAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        // WHY: The full native FK binds logical and physical IDs together. Source withdrawal
        // keeps that FK valid and deliberately leaves a matching, stale arc for the read to reject.
        var changed = await host
            .Set<GraphOwnerWitnessOriginal>()
            .Where(row => row.StorageId == 101)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Enabled, false), cancellationToken);

        var graph = host
            .Graph<GraphOwnerWitnessAccess>()
            .InGraph(1L)
            .Structural();

        var after = await graph
            .IncomingNeighborsOf(2L)
            .ToListAsync(cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        return new GraphOwnerWitnessResult(changed, after.Count, report.IsValid);
    }

    /// <summary>Seeds two origins whose later frontier has smaller physical original keys.</summary>
    internal static async Task PrepareContinuationAsync(
        DbContext host,
        bool adjacency,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var instances = sql.DelimitIdentifier("ScaleInstances");
        var id = sql.DelimitIdentifier("Id");
        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();

            // WHY: Identifiers come from the native delimiter; data remains a typed parameter.
            command.CommandText = $$"""INSERT INTO {{instances}} ({{id}}) VALUES (@instance)""";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@instance";
            parameter.DbType = DbType.Int64;
            parameter.Value = 1L;
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await InsertAsync(
            "ScaleNodes",
            ["GraphId", "Id"],
            302,
            index => [1L, index + 1L],
            cancellationToken
        );

        await InsertAsync(
            "ScaleEdges",
            ["GraphId", "Id", "Source", "Target"],
            600,
            index =>
            {
                var second = index >= 300;
                var local = index % 300;

                return
                [
                    1L, second
                        ? local + 1L
                        : local + 1001L,
                    second
                        ? 2L
                        : 1L,
                    local + 3L,
                ];
            },
            cancellationToken
        );

        if (adjacency)
        {
            await host
                .Graph<GraphScalabilityAccess>()
                .InGraph(1L)
                .Structural()
                .Maintenance()
                .RebuildAsync(cancellationToken);
        }

        async Task InsertAsync(
            string table,
            string[] columns,
            int count,
            Func<int, long[]> values,
            CancellationToken localCancellationToken
        )
        {
            // WHY: Fixture commands stay bounded on every provider; no graph-owned row is inserted directly.
            for (var offset = 0; offset < count; offset += 128)
            {
                var command = new StringBuilder("INSERT INTO ")
                    .Append(sql.DelimitIdentifier(table))
                    .Append(" (")
                    .AppendJoin(",", columns.Select(sql.DelimitIdentifier))
                    .Append(") VALUES ");

                var input = new List<object>();
                var end = Math.Min(count, offset + 128);

                for (var index = offset; index < end; index++)
                {
                    if (index != offset)
                    {
                        command.Append(',');
                    }

                    command.Append('(');
                    var row = values(index);

                    for (var ordinal = 0; ordinal < row.Length; ordinal++)
                    {
                        if (ordinal != 0)
                        {
                            command.Append(',');
                        }

                        command
                            .Append('{')
                            .Append(input.Count)
                            .Append('}');

                        input.Add(row[ordinal]);
                    }

                    command.Append(')');
                }

                await host.Database.ExecuteSqlRawAsync(command.ToString(), input, localCancellationToken);
            }
        }
    }

    /// <summary>Checks every pair, including original IDs lower than the preceding frontier's last ID.</summary>
    internal static void AssertContinuation(
        IReadOnlyList<GraphConnectionPair<long, long>> pairs
    )
    {
        Assert.Equal(600, pairs.Count);
        var actual = pairs
            .Select(pair => (pair.Source.Key, pair.Target.Key))
            .OrderBy(pair => pair.Item1)
            .ThenBy(pair => pair.Item2)
            .ToArray();

        var expected = Enumerable
            .Range(1, 2)
            .SelectMany(source => Enumerable
                .Range(3, 300)
                .Select(target => ((long)source, (long)target)))
            .ToArray();

        Assert.Equal(expected, actual);
        Assert.All(pairs, pair => Assert.True(pair.IsDirect));
    }
}

internal sealed class GraphOwnerWitnessAccess : GraphAccess<long, long, long> { }

internal sealed class GraphOwnerWitnessOriginal
{
    public long StorageId { get; set; }
    public long GraphId { get; set; }
    public long LogicalId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public bool Enabled { get; set; } = true;
}

internal sealed record GraphOwnerWitnessResult(
    int Changed,
    int AfterCount,
    bool IsValid
);
