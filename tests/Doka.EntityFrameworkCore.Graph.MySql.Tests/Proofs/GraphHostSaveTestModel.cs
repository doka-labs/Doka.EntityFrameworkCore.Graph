namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Keeps native Host-save fixture mapping and initialization in one test-owned place.</summary>
internal static class GraphHostSaveTestModel
{
    internal static async Task<NativeDatabase> CreateAsync(
        GraphDatabaseFixture fixture,
        string target,
        bool combined,
        CancellationToken cancellationToken,
        bool sourceUnion = false
    )
    {
        var database = await fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, combined, sourceUnion),
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext(tenant: 7);
        await InitializeOwnerAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (101,7,11,7,1)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`) VALUES (1,7,11,7)""",
            cancellationToken);

        return database;
    }

    internal static async Task InitializeOwnerAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        // WHY: This is Host-owned fixture initialization before any relevant transaction begins.
        // The selected native producer supplies its lifetime value; Graph does not generate Host stamps.
        // WHY: NativeGraphDefinitions also maps these nodes into the ordinary NativeGraphs
        // population. Its real parent row must exist before any shared NativeNode fixture row.
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        _ = await GraphHostLifetimeFixture.CreateAsync(context, "HostSaveLifetimes", cancellationToken);
        var lifetime = await GraphHostLifetimeFixture.NextAsync(context, "HostSaveLifetimes", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `HostSaveOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,{0},{1})""",
            new object[] { "state-" + lifetime.ToString(CultureInfo.InvariantCulture), lifetime },
            cancellationToken);
    }

    internal static NativeContext CreateSingleBatchContext(
        NativeDatabase database,
        IInterceptor observer
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureNativeOptions(
            options,
            pooling: false,
            reset: true,
            provider =>
            {
                provider.MaxBatchSize(1);
                provider.UseGraphs();
            });

        options.AddInterceptors(observer);
        var context = new NativeContext(options.Options)
        {
            Configuration = model => Configure(model, combined: false),
            UseAccessRuleFilter = true,
            TenantId = 7,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    internal static async Task AdvanceAsync(
        DbContext context,
        Owner owner,
        CancellationToken cancellationToken
    )
    {
        // WHY: The Host producer reserves a native nonreusing value. Graph treats its resulting
        // string as opaque and performs no parsing, incrementing or replacement generation.
        var value = await GraphHostLifetimeFixture.NextAsync(context, "HostSaveLifetimes", cancellationToken);
        owner.Revision = "state-" + value.ToString(CultureInfo.InvariantCulture);
    }

    internal static async Task<long> ScalarAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    internal static void ConfigureOwner(
        ModelBuilder model
    )
    {
        model
            .Entity<Owner>()
            .ToTable("HostSaveOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .Property(row => row.Revision)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<Sentinel>()
            .ToTable("HostSaveSentinels")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Sentinel>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Sentinel>()
            .Property(row => row.Value)
            .HasDefaultValue(0L);
    }

    internal static void Configure(
        ModelBuilder model,
        bool combined,
        bool sourceUnion = false
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        ConfigureOwner(model);
        model
            .Entity<NativeAccessRule>()
            .ToTable("NativeAccessRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.NodeId,
                row.TenantId,
            });

        model.HasGraph<Graph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Owner>(source =>
            {
                source
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision);

                if (combined)
                {
                    source.HasIncarnation(row => row.Revision);
                }
                else
                {
                    source.HasIncarnation(row => row.Incarnation);
                }
            });

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "host-save",
                proof => proof
                    .FromInstance<Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<NativeAccessRule>(row => row.GraphId));

            if (sourceUnion)
            {
                // WHY: The native source consumes the first proof's Rule dependency while this
                // second real proof contributes its separately protected dependency range.
                graph.HasHostReadProof<long>(
                    "source-union",
                    proof => proof
                        .FromInstance<Owner>()
                        .Nodes<NativeNode>()
                        .Edges<NativeEdge>()
                        .Dependency<Sentinel>(row => row.Id));
            }
        });
    }

    /// <summary>Declares an ordinary graph whose actual source consumes the Host Rule.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Graph : GraphAccess<long, long>;

    /// <summary>Owns the Host's opaque application-managed revision and native lifetime value.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner
    {
        /// <summary>Gets or sets the complete graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-prepared opaque revision.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets its Host-native sequence lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Records unrelated Host work preceding the graph save boundary.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Sentinel
    {
        /// <summary>Gets or sets the Host sentinel identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets an ordinary unselected Host value.</summary>
        public long Value { get; set; }
    }
}
