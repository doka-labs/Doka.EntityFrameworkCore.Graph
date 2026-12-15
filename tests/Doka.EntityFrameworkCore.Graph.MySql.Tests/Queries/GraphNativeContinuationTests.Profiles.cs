namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    /// <summary>Gets complete/partial pages, native GUID representations and the explicit codec fallback.</summary>
    public static TheoryData<string, string, int> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "composite", 384);
                cases.Add(target.Alias, "composite", 385);
                cases.Add(target.Alias, "text", 385);
                cases.Add(target.Alias, "binary-guid", 260);
                cases.Add(target.Alias, "text-guid", 260);
                cases.Add(target.Alias, "native-guid", 260);
                cases.Add(target.Alias, "converted", 260);
            }

            return cases;
        }
    }

    /// <summary>Gets independently counted sufficient and insufficient continuation budgets.</summary>
    public static TheoryData<string, bool> TightCaps
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Selected returns an indexable list; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    private static async Task<TightCursorObservation> ReadTightCursorAsync(
        IGraphEdgeCursor<long, long> cursor,
        GraphExecutionScope execution,
        NativeCommandProbe probe,
        CancellationToken cancellationToken
    )
    {
        List<long> values = [];
        List<long> held = [];
        var eof = false;
        var commandStart = probe.Commands.Count;
        var error = await Record.ExceptionAsync(async () =>
        {
            for (var page = 0; page < 8; page++)
            {
                commandStart = probe.Commands.Count;
                var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        values.Add(batch[index].EdgeKey);
                    }
                }

                held.Add(execution.RetainedRecords!.Value);
            }
        });

        var lastCommands = probe
            .Commands
            .Skip(commandStart)
            .ToArray();

        var beforeDispose = execution.RetainedRecords!.Value;
        await cursor.DisposeAsync();

        return new TightCursorObservation(

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            values.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            held.ToArray(),
            eof,
            error,
            lastCommands,
            beforeDispose,
            execution.RetainedRecords!.Value);
    }

    private static void AssertTightCompletion(
        TightCursorObservation actual,
        bool sufficient
    )
    {
        Assert.Equal(sufficient, actual.Eof);

        if (sufficient)
        {
            Assert.Null(actual.Error);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(actual.Error)
                    .Budget);

            var proof = Assert.Single(actual.LastCommands);

            // WHY: The denied read may prove that another original exists, but cannot project another candidate row.
            Assert.Matches(@"\A\s*SELECT\s+EXISTS\s*\(", proof.Sql);
        }
    }

    private static async Task SeedTightGraphAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        context.Add(new SeekInstance { Id = 7 });

        foreach (var id in new long[]
            {
                1,
                2,
                3,
                4,
                9,
            })
        {
            context.Add(
                new SeekNode
                {
                    StorageId = id,
                    GraphId = 7,
                    Id = id,
                });
        }

        for (var id = 1; id <= 5; id++)
        {
            context.Add(
                Edge(
                    id,
                    7,
                    id <= 3
                        ? 1
                        : 2,
                    id <= 3
                        ? "Z"
                        : "A",
                    true,
                    true));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static GraphStructuralRequest<long, long, long> Request(
        NativeContext context
    )
    {
        var scope = context
            .Graph<SeekGraph>()
            .InGraph(7);

        var binding = new GraphExecutionBinding<long>(scope.Binding, scope.Reference, null);

        return new GraphStructuralRequest<long, long, long>(
            binding,
            GraphStructuralOperation.ShortestPath,
            1,
            3,
            false,
            true,
            [],
            [],
            [],
            []);
    }

    private static void Configure(
        ModelBuilder model,
        string profile,
        bool nativeUuid
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureSeekNodes(model);
        ConfigureSeekEdges(model, profile, nativeUuid);
        model.HasGraph<SeekGraph>(graph =>
        {
            graph
                .HasIdentity("native.seek." + profile)
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<SeekInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<SeekNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<SeekEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Keep));
        });
    }

    private static void ConfigureSeekNodes(
        ModelBuilder model
    )
    {
        var instance = model.Entity<SeekInstance>();
        instance
            .ToTable("SeekGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model.Entity<SeekNode>();
        node
            .ToTable("SeekNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        node
            .Property(row => row.StorageId)
            .ValueGeneratedNever();
    }

    private static void ConfigureSeekEdges(
        ModelBuilder model,
        string profile,
        bool nativeUuid
    )
    {
        var edge = model.Entity<SeekEdge>();
        edge
            .ToTable("SeekEdges")
            .UseStorageEngine("InnoDB");

        // WHY: An unrelated locator must not require MariaDB's UUID type on ordinary MySQL profiles.
        // The explicit native-guid profile still maps uuid and must prove its real provider rejection there.
        edge
            .Property(row => row.GuidLocator)
            .HasColumnType(
                nativeUuid
                    ? "uuid"
                    : "binary(16)")
            .ValueGeneratedNever();

        edge
            .Property(row => row.Prefix)
            .HasMaxLength(64)
            .UseCollation(
                profile == "text"
                    ? "utf8mb4_unicode_ci"
                    : "utf8mb4_bin");

        edge
            .Property(row => row.Converted)
            .HasConversion<LocatorConverter>()
            .ValueGeneratedNever();

        if (profile is "binary-guid" or "text-guid" or "native-guid")
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.GuidLocator,
            });

            edge
                .Property(row => row.GuidLocator)
                .HasColumnType(
                    profile switch
                    {
                        "binary-guid" => "binary(16)",
                        "text-guid" => "char(36)",
                        _ => "uuid",
                    })
                .ValueGeneratedNever();
        }
        else if (profile == "converted")
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.Converted,
            });
        }
        else
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.Prefix,
                row.Order,
            });
        }

        edge.HasQueryFilter(row => row.Visible);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        string profile,
        int count,
        bool frontier,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(database, profile);
        context.AddRange(new SeekInstance { Id = 7 }, new SeekInstance { Id = 8 });

        foreach (var graph in new long[] { 7, 8 })
        {
            foreach (var id in new long[]
                {
                    1,
                    2,
                    3,
                    4,
                    9,
                })
            {
                context.Add(
                    new SeekNode
                    {
                        StorageId = graph * 100 + id,
                        GraphId = graph,
                        Id = id,
                    });
            }
        }

        for (var index = 1; index <= count; index++)
        {
            context.Add(
                Edge(
                    index,
                    7,
                    1,
                    profile == "frontier"
                        ? "Z"
                        : ProfilePrefix(profile, index),
                    true,
                    true));
        }

        // WHY: These raw addresses precede visible originals but must never consume their page limit.
        for (var index = 1; index <= 260; index++)
        {
            context.Add(Edge(10000 + index, 7, 1, "0", index % 2 == 0, index % 2 != 0));
        }

        context.Add(Edge(1, 8, 1, "0", true, true));

        if (frontier)
        {
            for (var index = 386; index <= 400; index++)
            {
                context.Add(Edge(index, 7, 2, "A", true, true));
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
