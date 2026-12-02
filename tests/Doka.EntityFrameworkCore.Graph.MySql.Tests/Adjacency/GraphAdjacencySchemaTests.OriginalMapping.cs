namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    private static void OriginalMapping<TEntity>(
        ModelBuilder model,
        string name,
        bool joined
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(name)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "Physical");
        entity
            .Property<Guid>("Physical")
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
            .Property<string>("KindText")
            .HasMaxLength(3)
            .UseCollation("utf8mb4_unicode_ci")
            .HasDefaultValue("U");

        entity
            .Property<Guid>("FromStorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<Guid>("ToStorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        if (joined)
        {
            entity
                .HasOne<NodeRow>("FromNode")
                .WithMany()
                .HasForeignKey("Graph", "Tenant", "FromStorageId")
                .OnDelete(DeleteBehavior.Restrict);

            entity
                .HasOne<NodeRow>("ToNode")
                .WithMany()
                .HasForeignKey("Graph", "Tenant", "ToStorageId")
                .OnDelete(DeleteBehavior.Restrict);
        }
        else
        {
            entity.Ignore("FromNode");
            entity.Ignore("ToNode");
        }
    }

    /// <summary>Faults one real selected reader after native execution while retaining its native disposal.</summary>
    private sealed class RemovalReaderFault : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _readFailure;

        public RemovalReaderFault(
            Exception readFailure,
            Exception cleanupFailure
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal string Prefix { get; set; } = "unarmed";
        internal bool Armed { get; set; }
        internal RemovalFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Reader = new RemovalFaultReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Cancels the actual catalog operation only after its genuine native dispatch.</summary>
    private sealed class CatalogCancellationFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly CancellationTokenSource _operation;

        public CatalogCancellationFault(
            CancellationTokenSource operation,
            Exception cleanup
        )
        {
            _operation = operation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal RemovalFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(
                    "SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,",
                    StringComparison.Ordinal)
                && command.CommandText.Contains(" FROM information_schema.STATISTICS ", StringComparison.Ordinal))
            {
                Reader = new RemovalFaultReader(result, null, _cleanup);
                _operation.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    private sealed record ArcRow(
        byte Orientation,
        string From,
        string To,
        byte Kind
    );

    /// <summary>Uses literal scope plus mapped values in a different order from the physical PK.</summary>
    public readonly record struct ScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Uses an actual literal node family and a natively collated textual component.</summary>
    public readonly record struct NodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Identifies separate named relationships independently of their physical source.</summary>
    public readonly record struct OriginalKey(
        byte Kind,
        string Name
    );

    /// <summary>Declares the simple derived-store fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleStoreGraph : GraphAccess<ScopeKey, NodeKey>;

    /// <summary>Declares the named derived-store fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedStoreGraph : GraphAccess<ScopeKey, NodeKey, OriginalKey>;

    /// <summary>Declares a fixed graph with an unmapped physical scope slot.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedStoreGraph : GraphAccess<long, NodeKey>;

    /// <summary>Owns a real graph instance in the fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InstanceRow
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; set; }
    }

    /// <summary>Owns a physical principal with independent identity and participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeRow : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets its textual graph key.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Owns the first independent physical relationship source.</summary>
    public sealed class OriginalA : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets its converted physical locator.</summary>
        public Guid Physical { get; init; }

        /// <summary>Gets or sets its logical relationship key.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored source coordinate.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored target coordinate.</summary>
        public string To { get; init; } = string.Empty;

        /// <summary>Gets or sets a natively collated structural-kind code.</summary>

        // WHY: EF Core materializes this mapped property through its setter.
        // ReSharper disable once AutoPropertyCanBeMadeGetOnly.Global
        public string KindText { get; init; } = "U";

        /// <summary>Gets or sets a custom numeric structural-kind code.</summary>
        public int KindNumber { get; init; }

        /// <summary>Gets or sets the stored source principal's converted physical FK.</summary>
        public Guid FromStorageId { get; init; }

        /// <summary>Gets or sets the stored target principal's converted physical FK.</summary>
        public Guid ToStorageId { get; init; }

        /// <summary>Gets or sets the actual joined source principal.</summary>
        public NodeRow? FromNode { get; init; }

        /// <summary>Gets or sets the actual joined target principal.</summary>
        public NodeRow? ToNode { get; init; }

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; init; }
    }

    /// <summary>Owns the second independent physical relationship source.</summary>
    public sealed class OriginalB : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets its converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets its logical relationship key.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored source coordinate.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored target coordinate.</summary>
        public string To { get; init; } = string.Empty;

        /// <summary>Gets or sets a natively collated structural-kind code.</summary>
        public string KindText { get; init; } = "U";

        /// <summary>Gets or sets a custom numeric structural-kind code.</summary>
        public int KindNumber { get; init; }

        /// <summary>Gets or sets the stored source principal's converted physical FK.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the stored target principal's converted physical FK.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual joined source principal.</summary>
        public NodeRow? FromNode { get; set; }

        /// <summary>Gets or sets the actual joined target principal.</summary>
        public NodeRow? ToNode { get; set; }

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; init; }
    }
}
