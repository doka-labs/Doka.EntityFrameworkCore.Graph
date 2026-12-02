namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Shares one real schema/data setup for the two maintenance test responsibilities.</summary>
public static class MaintenanceFixture
{
    internal static TheoryData<string, string, bool> Layouts()
    {
        var result = new TheoryData<string, string, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var layout in new[] { "native", "nodes", "originals", "both" })
            {
                result.Add(target.Alias, layout, false);
                result.Add(target.Alias, layout, true);
            }
        }

        return result;
    }

    internal static async Task<NativeDatabase> CreateAsync(
        GraphDatabaseFixture servers,
        string target,
        string layout,
        bool named,
        CancellationToken cancellationToken,
        bool online = false
    )
    {
        var database = await servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout, named, online),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await ExecuteAsync(context, "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)", cancellationToken);
            await ExecuteAsync(
                context,
                """
                INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
                VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
                (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok'),
                (UNHEX('33333333333333333333333333333333'), 7, 'isolate', 1, 'ok'),
                (UNHEX('44444444444444444444444444444444'), 7, 'lonely', 1, 'ok'),
                (UNHEX('99999999999999999999999999999999'), 99, 'first', 1, 'ok')
                """,
                cancellationToken);

            await ExecuteAsync(
                context,
                """
                INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
                VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1),
                (UNHEX('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB'), 7, 'second', 'first', 'U', 1),
                (UNHEX('CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC'), 7, 'isolate', 'isolate', 'U', 1),
                (UNHEX('DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD'), 99, 'first', 'first', 'D', 1)
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    /// <summary>Uses the same owned transport and actual fixture mapping before schema creation.</summary>
    internal static NativeContext CreateUninitializedContext(
        NativeDatabase database,
        string layout,
        bool named
    )
    {
        var builder = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(builder, false, true);
        var context = new NativeContext(builder.Options)
        {
            Configuration = model => Configure(model, layout, named),
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        bool online = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<Instance>()
            .ToTable("MaintGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Instance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("MaintNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        // WHY: The canonical identity is independent of the physical PK. Declare the Host
        // column requirement explicitly instead of relying on a graph role to change its schema.
        model
            .Entity<Node>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Node>()
            .Property(row => row.Payload)
            .HasColumnType("longtext");

        model
            .Entity<Node>()
            .HasQueryFilter(row => row.Payload != "exclude");

        model
            .Entity<Original>()
            .ToTable("MaintOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Original>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Original>()
            .Property(row => row.From)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Original>()
            .Property(row => row.To)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<Original>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();

        if (named)
        {
            model.HasGraph<NamedGraph>(graph => Graph(graph, layout, online));
        }
        else
        {
            model.HasGraph<SimpleGraph>(graph => Graph(graph, layout, online));
        }
    }

    private static void Graph<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string layout,
        bool online
    )
        where TGraph : GraphAccess
    {
        graph
            .IsMixed()
            .AllowSelfEdges();

        if (typeof(TGraph) == typeof(NamedGraph))
        {
            graph.IsMultigraph();
        }

        graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<Node>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Id)
            .WhereSource(row => row.Enabled));

        graph.Edges<Original>(source =>
        {
            source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind, "D", "U")
                .WhereSource(row => row.Enabled);

            if (typeof(TGraph) == typeof(NamedGraph))
            {
                source.HasEdgeKey(row => row.StorageId);
            }
        });

        graph.Adjacency(storage =>
        {
            storage.ToTables("Maint_");

            if (online)
            {
                storage.EnableOnlineRebuild();
            }

            if (layout is "nodes" or "both")
            {
                storage.CompactNodeReferences();
            }

            if (layout is "originals" or "both")
            {
                storage.CompactOriginalReferences();
            }
        });
    }

    internal static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Uses structural simple-edge identities over wide canonical node keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleGraph : GraphAccess<long, string>;

    /// <summary>Uses independent wide original identities and the same canonical node population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedGraph : GraphAccess<long, string, Guid>;

    /// <summary>Supplies the actual mapped instance lifetime row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Instance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies a wide physical principal and an independently scoped canonical node.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the wide physical principal identity.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical native Unicode node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an unused client payload consumed only by the server filter.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Supplies authoritative mapped originals without Graph-managed Host tracking.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Original : INativeHostEntity
    {
        /// <summary>Records actual Host construction during observed graph execution.</summary>
        public Original()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and independently named original key.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the complete instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the original source key.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the original target key.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the custom native kind constant.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }
    }
}
