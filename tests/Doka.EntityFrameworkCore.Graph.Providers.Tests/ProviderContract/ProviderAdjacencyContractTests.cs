namespace Doka.Graph.Providers.Tests;

/// <summary>Checks actual derived reads, corruption detection and explicit native rebuild recovery.</summary>
public sealed partial class ProviderAdjacencyContractTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderAdjacencyContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static bool UsesOriginalAndArcs(
        string sql
    ) => sql.Contains("ProviderEdges", StringComparison.Ordinal)
        && sql.Contains("ProviderAdjacencyMultiArc", StringComparison.Ordinal);

    private static async Task RemoveArcAsync(
        ProviderContext host,
        long key,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var table = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        var text = $$"""
            DELETE
            FROM {{
                sql.DelimitIdentifier(table.GetTableName()!, table.GetSchema())
            }}
            WHERE {{sql.DelimitIdentifier("L0")}} = {0}
            """;

        // WHY: This deliberate out-of-contract corruption exercises the explicit maintenance
        // boundary. No Graph writer is allowed to silently manufacture a new coverage proof here.
        _ = await host.Database.ExecuteSqlRawAsync(text, new object[] { key }, cancellationToken);
    }

    private static async Task<long> CountArcsAsync(
        ProviderContext host,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var table = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*)
            FROM {{
                sql.DelimitIdentifier(table.GetTableName()!, table.GetSchema())
            }}
            """;

        var count = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private sealed class DirectContext : DbContext
    {
        public DirectContext(
            DbContextOptions<DirectContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<DirectNode>()
                .ToTable("ProviderNodes")
                .HasKey(row => row.Id);

            model
                .Entity<DirectNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DirectEdge>()
                .ToTable("ProviderEdges")
                .HasKey(row => row.Id);

            model
                .Entity<DirectEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<DirectGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.direct-reference")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph()
                    .AllowSelfEdges();

                graph.Nodes<DirectNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<DirectEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideGraph : GraphAccess<long, Guid, Guid>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideNode
    {
        public Guid Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideEdge
    {
        public Guid Id { get; set; }
        public Guid Source { get; set; }
        public Guid Target { get; set; }
        public EdgeKind Kind { get; set; }
    }

    private sealed class MappedContext : DbContext
    {
        public MappedContext(
            DbContextOptions<MappedContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<MappedInstance>()
                .ToTable("MappedInstances")
                .HasKey(row => row.Id);

            model
                .Entity<MappedInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<MappedNode>()
                .ToTable("MappedNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<MappedNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<MappedGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.mapped-retirement")
                    .IsDirected();

                graph.Instances<MappedInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<MappedNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Adjacency(storage => storage
                    .ToTables("MappedAdjacency")
                    .CompactNodeReferences());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    private sealed class Reads : DbCommandInterceptor
    {
        internal ConcurrentQueue<string> Commands { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default
            )
        {
            Commands.Enqueue(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }
}
