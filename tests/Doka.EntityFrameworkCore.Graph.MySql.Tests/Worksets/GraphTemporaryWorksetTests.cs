namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    private static readonly string[] s_caseDistinctInputs = ["Case", "CASE"];
    private static readonly string[] s_expectedOrdinalCaseValues = ["CASE", "Case"];
    private static readonly string[] s_expectedStringOperationIdG0Sequence = ["OperationId", "G0", "Sequence"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphTemporaryWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, int> BatchSizes
    {
        get
        {
            var cases = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 1);
                cases.Add(target.Alias, 128);
                cases.Add(target.Alias, 129);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> ResetModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static void ConfigureLatin1(
        ModelBuilder model
    ) => ConfigureWorkspaceStrings(model, 64, "latin1", "latin1_bin");

    private static void ConfigureWideUtf8(
        ModelBuilder model
    ) => ConfigureWorkspaceStrings(model, 765, "utf8mb4", "utf8mb4_bin");

    private static void ConfigureWorkspaceStrings(
        ModelBuilder model,
        int length,
        string characterSet,
        string collation
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceNode>()
            .ToTable("WorkspaceNodes")
            .UseStorageEngine("InnoDB")
            .HasCharSet(characterSet)
            .HasKey(row => row.StorageId);

        model
            .Entity<WorkspaceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceNode>()
            .Property(row => row.Id)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model
            .Entity<WorkspaceEdge>()
            .ToTable("WorkspaceEdges")
            .UseStorageEngine("InnoDB")
            .HasCharSet(characterSet)
            .HasKey(row => row.StorageId);

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.From)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model
            .Entity<WorkspaceEdge>()
            .Property(row => row.To)
            .IsRequired()
            .HasColumnType($$"""varchar({{length.ToString(CultureInfo.InvariantCulture)}})""")
            .HasMaxLength(length)
            .UseCollation(collation);

        model.HasGraph<WorkspaceGraph>(graph =>
        {
            graph
                .HasIdentity("native.workspace." + characterSet + "." + length.ToString(CultureInfo.InvariantCulture))
                .IsDirected()
                .IsMultigraph();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<WorkspaceNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<WorkspaceEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.StorageId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    private static async Task SeedLongNodesAsync(
        NativeDatabase database,
        IEnumerable<long> keys,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.AddRange(
            keys.Select(key => new NativeNode
            {
                GraphId = 7,
                Id = key,
            }));

        await seed.SaveChangesAsync(cancellationToken);
    }

    internal static async Task<TNodeKey[]> DrainAsync<TNodeKey>(
        GraphWorkset<TNodeKey> workset,
        int maximum,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
    {
        List<TNodeKey> nodes = [];

        while (true)
        {
            using var portion = await workset.ReadCurrentAsync(maximum, cancellationToken);

            if (portion is null)
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                return nodes.ToArray();
            }

            nodes.AddRange(portion.Nodes);
        }
    }

    internal static async Task<object?> ScalarAsync(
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

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task ExecuteHostAsync(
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

    /// <summary>Declares native string identity with a narrow independent multigraph edge key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceGraph : GraphAccess<long, string, int>;

    /// <summary>A real host population whose physical locator does not inflate its native unique suffix.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceNode : INativeHostEntity
    {
        /// <summary>Gets or sets the narrow physical locator.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete canonical string identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>A real host edge retaining its narrow primary key as independent graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WorkspaceEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical and canonical edge identity.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete target identity.</summary>
        public string To { get; set; } = string.Empty;
    }
}
