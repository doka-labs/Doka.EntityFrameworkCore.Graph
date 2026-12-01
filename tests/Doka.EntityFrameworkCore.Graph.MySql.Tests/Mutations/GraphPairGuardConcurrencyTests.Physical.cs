namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    private static void Physical<TEntity>(
        ModelBuilder model,
        string table,
        bool joined,
        string family
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(table)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "StorageId");
        entity.HasIndex("Graph", "Tenant", "Name");
        entity
            .Property<Guid>("StorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<string>("Name")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("From")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("To")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("Payload")
            .HasMaxLength(512);

        if (typeof(TEntity) == typeof(GuardOriginalA))
        {
            if (!joined
                || family is "same")
            {
                entity.Ignore("OtherFromNode");
            }

            if (!joined
                || family is not "disjoint")
            {
                entity.Ignore("OtherToNode");
            }

            if (joined && family is not "same")
            {
                entity.Ignore("FromNode");
            }

            if (joined && family is "disjoint")
            {
                entity.Ignore("ToNode");
            }
        }

        if (joined)
        {
            entity
                .Property<Guid>("FromStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");

            entity
                .Property<Guid>("ToStorageId")
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("utf8mb4_bin");
        }
        else
        {
            entity.Ignore("FromStorageId");
            entity.Ignore("ToStorageId");
            entity.Ignore("FromNode");
            entity.Ignore("ToNode");
        }
    }

    /// <summary>Rejects any accidental native connection opening in the offline endpoint-population control.</summary>
    private sealed class GuardOfflineConnection : DbConnectionInterceptor
    {
        internal int OpeningAttempts { get; private set; }

        /// <inheritdoc />
        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        ) => throw Reject();

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw Reject();

        private InvalidOperationException Reject()
        {
            OpeningAttempts++;

            return new InvalidOperationException("The offline endpoint-population control attempted database IO.");
        }
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    /// <summary>Fails exactly one real header INSERT at the selected command boundary.</summary>
    private sealed class HeaderInsertFault : DbCommandInterceptor
    {
        private readonly bool _afterDispatch;

        public HeaderInsertFault(
            bool afterDispatch
        )
        {
            _afterDispatch = afterDispatch;
        }

        internal Exception Failure { get; } = new InvalidOperationException("The owned header INSERT was interrupted.");
        internal bool Triggered { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Trigger(command, after: false);

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            Trigger(command, after: true);

            return ValueTask.FromResult(result);
        }

        private void Trigger(
            DbCommand command,
            bool after
        )
        {
            if (!Triggered
                && after == _afterDispatch
                && command.CommandText.StartsWith("INSERT INTO `GuardAdj_Scope`", StringComparison.Ordinal))
            {
                Triggered = true;

                throw Failure;
            }
        }
    }

    /// <summary>Retains all scope coordinates, including its virtual domain coordinate.</summary>
    /// <param name="Domain">The declared virtual scope kind.</param>
    /// <param name="Tenant">The actual Host tenant.</param>
    /// <param name="Graph">The local Host graph.</param>
    public readonly record struct GuardScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Retains native string identity separately from its virtual resource kind.</summary>
    /// <param name="Kind">The declared virtual node kind.</param>
    /// <param name="Name">The complete native string identity.</param>
    public readonly record struct GuardNodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Retains a complete logical multiedge identity independently of its original locator.</summary>
    /// <param name="Kind">The declared virtual edge namespace.</param>
    /// <param name="Name">The native logical identity.</param>
    public readonly record struct GuardEdgeKey(
        byte Kind,
        string Name
    );

    /// <summary>Provides a simple undirected test graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardSimpleGraph : GraphAccess<GuardScopeKey, GuardNodeKey>;

    /// <summary>Provides an independently named undirected test multigraph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardNamedGraph : GraphAccess<GuardScopeKey, GuardNodeKey, GuardEdgeKey>;

    /// <summary>Uses the same context with an independent definition to detect cross-frame binding mistakes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOtherGraph : GraphAccess<GuardScopeKey, GuardNodeKey>;

    /// <summary>Uses no physical graph-instance source or mapped physical scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardFixedGraph : GraphAccess<long, GuardNodeKey>;

    /// <summary>Stores the Host's own scope and an independently observable transaction sentinel.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardScope
    {
        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the Host tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the Host-before-Graph sentinel.</summary>
        public long Sentinel { get; set; }
    }

    /// <summary>Stores a wide converted physical locator and native-collated canonical identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction independently of scalar projections.</summary>
        public GuardNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the actual converted physical primary-key component.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the native-collated public identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the global soft-delete predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed physical payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets the independently changing navigation used only by a negative prerequisite case.</summary>
        public List<GuardRule> Rules { get; } = [];
    }

    /// <summary>Stores another resource family whose native identifiers deliberately coincide.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOtherNode : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOtherNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the coincident converted native physical identity.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets the coincident native-collated canonical identifier.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets current graph participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores one independent participation dependency for an explicitly unsupported direct profile.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardRule
    {
        /// <summary>Gets or sets the rule identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets rule participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Stores the first actual physical original source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOriginalA : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOriginalA()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets an independent multigraph identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored original source endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored original target endpoint.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete physical source FK coordinate in the joined profile.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the complete physical target FK coordinate in the joined profile.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual source principal in the joined profile.</summary>
        public GuardNode? FromNode { get; set; }

        /// <summary>Gets or sets the actual target principal in the joined profile.</summary>
        public GuardNode? ToNode { get; set; }

        /// <summary>Gets or sets an actually different source principal with coincident property names.</summary>
        public GuardOtherNode? OtherFromNode { get; set; }

        /// <summary>Gets or sets the other resource family's actual target principal.</summary>
        public GuardOtherNode? OtherToNode { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the ordinary global predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets physical payload outside the address index.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>Stores a genuinely separate physical source sharing the same logical graph namespace.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GuardOriginalB : INativeHostEntity
    {
        /// <summary>Records actual Host construction.</summary>
        public GuardOriginalB()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the local graph.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the tenant.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid StorageId { get; set; }

        /// <summary>Gets or sets an independent multigraph identity.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored source endpoint.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the stored target endpoint.</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete physical source FK coordinate in the joined profile.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the complete physical target FK coordinate in the joined profile.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual source principal in the joined profile.</summary>
        public GuardNode? FromNode { get; set; }

        /// <summary>Gets or sets the actual target principal in the joined profile.</summary>
        public GuardNode? ToNode { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the global predicate value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed physical payload.</summary>
        public string Payload { get; set; } = string.Empty;
    }
}
