namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies native initialization, version ownership, stale no-ops and remove/reinsert incarnations.</summary>
public sealed partial class GraphPublicVersionTests
{
    private static readonly GraphData<string> s_payload = new("version.payload");
    private readonly GraphDatabaseFixture _fixture;

    public GraphPublicVersionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs real native profiles with actual Host-owned revision generation and its absent control.</summary>
    public static TheoryData<string, bool> MappedRevisionCases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, true);
                result.Add(target.Alias, false);
            }

            return result;
        }
    }

    private static SimpleEdgeKey<string> Key(
        string first = "Alpha",
        string second = "Beta"
    ) => new(first, second, EdgeKind.Directed);

    private static async Task<string> NativeStampHexAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT HEX(`PrivateVersion`) FROM `VersionNodeProofs` WHERE `OwnerAddress0` = 'Alpha'";

        return Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
    }

    internal static async Task SeedAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `VersionNodes` (`Id`) VALUES ('Alpha'), ('Beta')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `VersionEdges` (`Id`, `From`, `To`) VALUES (1, 'Alpha', 'Beta')",
            cancellationToken);
    }

    internal static void Configure(
        ModelBuilder model
    ) => Configure(model, mapped: false);

    private static void Configure(
        ModelBuilder model,
        bool mapped
    ) => Configure(model, mapped, splitInstance: false);

    internal static void Configure(
        ModelBuilder model,
        bool mapped,
        bool splitInstance,
        bool filtered = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        ConfigureHostRows(model, splitInstance);
        model.HasGraph<VersionGraph>(graph => ConfigureGraph(graph, mapped, splitInstance, filtered));
    }

    private static void ConfigureHostRows(
        ModelBuilder model,
        bool splitInstance
    )
    {
        model
            .Entity<VersionNode>()
            .ToTable("VersionNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<VersionNode>()
            .Property(row => row.Id)
            .HasMaxLength(64)
            .ValueGeneratedNever();

        model
            .Entity<VersionNode>()
            .Property(row => row.GraphId)
            .HasDefaultValue(7L);

        model
            .Entity<VersionEdge>()
            .ToTable("VersionEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<VersionEdge>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<VersionEdge>()
            .Property(row => row.From)
            .HasMaxLength(64);

        model
            .Entity<VersionEdge>()
            .Property(row => row.To)
            .HasMaxLength(64);

        model
            .Entity<VersionEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(64)
            .HasDefaultValue("before");

        model
            .Entity<VersionEdge>()
            .Property(row => row.Revision)
            .HasMaxLength(64)
            .HasDefaultValue("initial");

        model
            .Entity<VersionEdge>()
            .Property(row => row.GraphId)
            .HasDefaultValue(7L);

        if (splitInstance)
        {
            model
                .Entity<VersionInstance>()
                .ToTable("VersionInstances")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<VersionInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionInstance>()
                .Property(row => row.Active)
                .HasDefaultValue(true);
        }
    }

    private static void ConfigureGraph(
        GraphModelBuilder<VersionGraph> graph,
        bool mapped,
        bool splitInstance,
        bool filtered
    )
    {
        graph.IsDirected();
        if (splitInstance)
        {
            graph.PrivateInstanceProofs(proof => proof
                .Incarnation()
                .ToTable("VersionInstanceProofs"));

            graph.Instances<VersionInstance>(instance => instance
                .HasGraphKey(row => row.Id)
                .WhereSource(row => row.Active)
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("VersionOwnerProofs"))
                .GraphOwned());
        }
        else
        {
            graph
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("VersionInstanceProofs"));
        }

        graph.HostNodes<VersionNode>(node =>
        {
            node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("VersionNodeProofs"));

            if (splitInstance)
            {
                node.HasGraphKey(row => row.GraphId);
            }
        });

        graph.Edges<VersionEdge>(edge =>
        {
            edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasData(s_payload, data => data.Map(value => value, row => row.Payload));

            if (filtered)
            {
                edge.WhereSource(row => row.Payload != "withdrawn");
            }

            if (splitInstance)
            {
                edge.HasGraphKey(row => row.GraphId);
            }

            if (mapped)
            {
                edge
                    .HasVersion(row => row.Revision)
                    .PrivateProofs(proof => proof
                        .Incarnation()
                        .ToTable("VersionEdgeProofs"));
            }
            else
            {
                edge.PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("VersionEdgeProofs"));
            }
        });
    }

    /// <summary>Uses graph-owned private stamps with actual native case-insensitive string identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionGraph : GraphAccess<long, string>;

    /// <summary>Supplies a native canonical principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionNode : INativeHostEntity
    {
        /// <summary>Gets or sets the complete native node identity.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies an original with independent generated physical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the original's physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the target identity.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the independently mapped payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets or sets the opaque revision advanced only by the actual Host-owned generator.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies the authoritative lifetime owner with private version supplementation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class VersionInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the complete instance identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets authoritative instance participation without deleting retained Host rows.</summary>
        public bool Active { get; set; } = true;
    }

    private sealed class FailPrivateInsert : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FailPrivateInsert(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal int Effects { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("INSERT INTO `VersionNodeProofs`", StringComparison.Ordinal)
                && Effects++ == 0)
            {
                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
