namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks compiled managed key orders against native SQL order and independent provider rules.</summary>
public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Retains a numeric enum order independently of declaration naming.</summary>
    public enum OrderCategory
    {
        /// <summary>Identifies the earlier numeric value.</summary>
        Earlier = -4,

        /// <summary>Identifies the later numeric value.</summary>
        Later = 7,
    }

    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    private static OrderContext Create(
        SqliteConnection connection
    ) => new(
        new DbContextOptionsBuilder<OrderContext>().UseSqlite(connection)
            .Options);

    private static async Task<bool> ScalarParity<T>(
        OrderContext context,
        string property,
        Expression<Func<OrderRow, T>> projection,
        CancellationToken cancellationToken
    )
    {
        var key = Key<T>(context, [property], [[]]);
        var comparer = GraphNodeIndexKeyOrder.Create<T>(key, false, GraphNodeIndexNullOrder.Unspecified, Sqlite);
        var query = context.Rows.Select(projection);
        var native = await query
            .OrderBy(value => value)
            .ToArrayAsync(cancellationToken);

        var managed = await query.ToArrayAsync(cancellationToken);
        Array.Sort(managed, comparer);

        return native.Length == managed.Length
            && native
                .Zip(managed)
                .All(pair => comparer.Compare(pair.First, pair.Second) is 0);
    }

    private static GraphKeyDescriptor Key<TKey>(
        OrderContext context,
        string[] names,
        string[][] paths,
        string? collation = null
    )
    {
        var entity = context.Model.FindEntityType(typeof(OrderRow))!;
        var properties = names
            .Select(name =>
            {
                var property = entity.FindProperty(name)!;
                var mapping = property.GetRelationalTypeMapping();
                var facts = new GraphNativePropertyFacts(
                    entity.Name,
                    name,
                    "Rows",
                    null,
                    name,
                    mapping.StoreType,
                    collation,
                    mapping.Converter?.ProviderClrType ?? property.ClrType,
                    property.IsNullable,
                    null,
                    null,
                    null,
                    null);

                return new GraphPropertyDescriptor(property, [facts]);
            })
            .ToArray();

        return new GraphKeyDescriptor(typeof(TKey), properties, null, null, null, canonicalPaths: paths);
    }

    /// <summary>Identifies one converted model scalar without implying its provider order.</summary>
    public readonly record struct SortCode(long Value);

    /// <summary>Retains the exact ordered canonical components.</summary>

    // WHY: Graph's key comparer reads these members through the declared component paths.
    public readonly record struct CompoundKey(

        // WHY: Graph's key comparer reads Group through the declared component path.
        // ReSharper disable once NotAccessedPositionalProperty.Global
        int Group,

        // WHY: Graph's key comparer reads Rank through the declared component path.
        // ReSharper disable once NotAccessedPositionalProperty.Global
        int? Rank,

        // WHY: Graph's key comparer reads Code through the declared component path.
        // ReSharper disable once NotAccessedPositionalProperty.Global
        SortCode Code
    );

    /// <summary>Provides actual mapped scalar storage for native order probes.</summary>
    public sealed class OrderContext : DbContext
    {
        /// <summary>Uses the caller-owned native SQLite connection.</summary>
        public OrderContext(
            DbContextOptions<OrderContext> options
        ) : base(options) { }

        /// <summary>Gets the native ordering population.</summary>
        public DbSet<OrderRow> Rows => Set<OrderRow>();

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<OrderRow>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.Code)
                .HasConversion(value => -value.Value, value => new SortCode(-value));

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.SqlGuid)
                .HasColumnType("uniqueidentifier");

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.SqlBinary)
                .HasColumnType("varbinary");

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.FloatingValue)
                .HasColumnType("double precision");
        }
    }

    /// <summary>Contains nullable, converted and text components for native parity checks.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OrderRow
    {
        /// <summary>Gets or sets the unique fixture locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first compound coordinate.</summary>
        public int Group { get; set; }

        /// <summary>Gets or sets the explicitly nullable coordinate.</summary>
        public int? Rank { get; set; }

        /// <summary>Gets or sets a model scalar whose native order is reversed by conversion.</summary>
        public SortCode Code { get; set; }

        /// <summary>Gets or sets a native text value.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Gets or sets a uniqueidentifier-shaped metadata value for independent SQL Server proof.</summary>
        public Guid SqlGuid { get; set; }

        /// <summary>Gets or sets a varbinary-shaped metadata value for independent SQL Server proof.</summary>
        public byte[] SqlBinary { get; set; } = [];

        /// <summary>Gets or sets a PostgreSQL floating-point-shaped metadata value for NaN order proof.</summary>
        public double FloatingValue { get; set; }

        /// <summary>Gets or sets a native boolean scalar.</summary>
        public bool Flag { get; set; }

        /// <summary>Gets or sets an enum with numeric native storage.</summary>
        public OrderCategory Category { get; set; }

        /// <summary>Gets or sets an ordinary native BLOB.</summary>
        public byte[] Blob { get; set; } = [];

        /// <summary>Gets or sets an ordered date and clock value.</summary>
        public DateTime Instant { get; set; }

        /// <summary>Gets or sets an ordered date value.</summary>
        public DateOnly Day { get; set; }

        /// <summary>Gets or sets an ordered clock value.</summary>
        public TimeOnly Clock { get; set; }

        /// <summary>Gets or sets a canonical ASCII GUID representation.</summary>
        public Guid CanonicalGuid { get; set; }
    }
}
