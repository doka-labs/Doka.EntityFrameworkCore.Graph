namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks public exact-cost terminals and setters against independent literal native originals.</summary>
public sealed partial class GraphCostExecutionTests
{
    private static readonly GraphCosts<long> s_longCosts = GraphCosts.Int64("cost.long");
    private static readonly GraphCosts<decimal> s_decimalCosts = GraphCosts.Decimal("cost.decimal");
    private static readonly GraphSignedCosts<long> s_signedLongCosts = GraphCosts.SignedInt64("cost.signed.long");

    private static readonly GraphSignedCosts<decimal> s_signedDecimalCosts =
        GraphCosts.SignedDecimal("cost.signed.decimal");

    private readonly GraphDatabaseFixture _fixture;

    public GraphCostExecutionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => await host.Database.ExecuteSqlRawAsync(
        "INSERT INTO `CostNodes` (`Id`) VALUES (1),(2),(3),(4)",
        cancellationToken);

    private static void AssertOwnership(
        NativeDatabase database,
        NativeContext host,
        IDbContextTransaction transaction
    )
    {
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            host.Database.GetDbConnection()
                .State);
    }

    internal static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<CostNode>()
            .ToTable("CostNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CostNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CostEdge>()
            .ToTable("CostEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CostEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CostEdge>()
            .Property(row => row.LongCost)
            .HasDefaultValue(1L);

        model
            .Entity<CostEdge>()
            .Property(row => row.DecimalCost)
            .HasPrecision(65, 20)
            .HasDefaultValue(1m);

        model
            .Entity<CostEdge>()
            .Property(row => row.SignedLong)
            .HasDefaultValue(1L);

        model
            .Entity<CostEdge>()
            .Property(row => row.SignedDecimal)
            .HasPrecision(65, 20)
            .HasDefaultValue(1m);

        model.HasGraph<CostGraph>(graph =>
        {
            graph
                .HasIdentity("native.cost.exact")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostInstanceProofs"));

            graph.HostNodes<CostNode>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostNodeProofs")));

            graph.Edges<CostEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .Costs(
                    s_longCosts,
                    cost => cost
                        .Read(row => row.LongCost!.Value)
                        .WriteTo(row => row.LongCost))
                .Costs(
                    s_decimalCosts,
                    cost => cost
                        .Read(row => row.DecimalCost!.Value)
                        .WriteTo(row => row.DecimalCost))
                .Costs(
                    s_signedLongCosts,
                    cost => cost
                        .Read(row => row.SignedLong!.Value)
                        .WriteTo(row => row.SignedLong))
                .Costs(
                    s_signedDecimalCosts,
                    cost => cost
                        .Read(row => row.SignedDecimal!.Value)
                        .WriteTo(row => row.SignedDecimal))
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostEdgeProofs")));
        });
    }

    private static void ConfigurePartial(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<UnpricedEdge>()
            .ToTable("UnpricedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<UnpricedEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<CostGraph>(graph => graph.Edges<UnpricedEdge>(edge => edge
            .HasEdgeKey(row => row.Id)
            .HasSource(row => row.FromId)
            .HasTarget(row => row.ToId)));
    }

    private sealed class CancelCostProjection : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;

        public CancelCostProjection(
            CancellationTokenSource cancellation
        )
        {
            _cancellation = cancellation;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && !Triggered
                && command.CommandText.Contains("CostEdges", StringComparison.Ordinal)
                && command.CommandText.Contains("LongCost", StringComparison.Ordinal))
            {
                Triggered = true;
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Provides exact mapped costs with independent logical edge identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostGraph : GraphAccess<long, long, long>;

    /// <summary>Provides the real node population without materializing entities in graph queries.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostNode : INativeHostEntity
    {
        /// <summary>Records construction during graph execution.</summary>
        public CostNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies all four exact role variants and nullable persisted missing-value controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostEdge : INativeHostEntity
    {
        /// <summary>Records construction during graph execution.</summary>
        public CostEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the nonnegative long role's native storage.</summary>
        public long? LongCost { get; set; }

        /// <summary>Gets or sets the nonnegative decimal role's native storage.</summary>
        public decimal? DecimalCost { get; set; }

        /// <summary>Gets or sets the signed long role's native storage.</summary>
        public long? SignedLong { get; set; }

        /// <summary>Gets or sets the signed decimal role's native storage.</summary>
        public decimal? SignedDecimal { get; set; }
    }

    /// <summary>Supplies a heterogeneous original source without an effective selected cost role.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnpricedEdge
    {
        /// <summary>Gets or sets the original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }
    }
}
