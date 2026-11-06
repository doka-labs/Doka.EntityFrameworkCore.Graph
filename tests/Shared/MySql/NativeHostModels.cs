namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Marks actual host entities observed by the native materialization controls.</summary>
public interface INativeHostEntity { }

/// <summary>Supplies fresh tenant parameters while reusing the actual configured host model.</summary>
public sealed class NativeContext : DbContext
{
    /// <summary>Creates a host context with its existing native provider options.</summary>
    /// <param name="options">The options belonging to this host database.</param>
    public NativeContext(
        DbContextOptions<NativeContext> options
    ) : base(options) { }

    internal Action<ModelBuilder> Configuration { get; init; } = NativeGraphDefinitions.ConfigureScalar;
    internal bool UseHostFilters { get; init; }
    internal bool UseAccessRuleFilter { get; init; }
    internal Version EngineVersion { get; init; } = new(10, 11, 19);

    /// <summary>Gets or sets the current host tenant used by native EF global filters.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the current flag consumed by the second named host filter.</summary>
    public bool IncludeDisabled { get; set; }

    /// <summary>Gets the actual DbSet property consumed inside the correlated host filter.</summary>
    public DbSet<NativeAccessRule> AccessRules => Set<NativeAccessRule>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        if (!UseAccessRuleFilter)
        {
            modelBuilder.Ignore<NativeAccessRule>();
        }

        Configuration(modelBuilder);

        if (UseHostFilters)
        {
            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter("HostTenant", row => row.TenantId == TenantId);

            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter("HostEnabled", row => row.Enabled || IncludeDisabled);

            modelBuilder
                .Entity<NativeEdge>()
                .HasQueryFilter("HostTenant", row => row.TenantId == TenantId);

            modelBuilder
                .Entity<NativeEdge>()
                .HasQueryFilter("HostEnabled", row => row.Enabled || IncludeDisabled);
        }

        if (UseAccessRuleFilter)
        {
            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter(
                    "HostRules",
                    row => AccessRules.Any(rule => rule.GraphId == row.GraphId
                        && rule.NodeId == row.Id
                        && rule.TenantId == TenantId));
        }
    }
}

internal sealed class NativeModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(
        DbContext context,
        bool designTime
    ) => context is NativeContext native
        ? (context.GetType(), native.Configuration, native.UseHostFilters, native.UseAccessRuleFilter,
            native.EngineVersion, designTime)
        : (context.GetType(), designTime);
}

/// <summary>The native graph definition used by the first real direct-reader control.</summary>
public sealed class NativeDirectedGraph : GraphAccess<long, long> { }

/// <summary>An existing host row defining a graph population.</summary>
public sealed class NativeGraphInstance : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeGraphInstance()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the complete graph instance identity.</summary>
    public long Id { get; set; }
}

/// <summary>An ordinary flat host node with a separate physical locator.</summary>
public sealed class NativeNode : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeNode()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the host storage locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical node identity within its graph.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the host tenant for native global-filter controls.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the mapped admission value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets an unrelated host payload which direct reads must not materialize.</summary>
    public string? Payload { get; set; }
}

/// <summary>An ordinary directed host edge, retaining its own physical locator.</summary>
public sealed class NativeEdge : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeEdge()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the unique host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the source node identity.</summary>
    public long FromId { get; set; }

    /// <summary>Gets or sets the target node identity.</summary>
    public long ToId { get; set; }

    /// <summary>Gets or sets the host tenant for native global-filter controls.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the mapped admission value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets an unrelated host payload which direct reads must not materialize.</summary>
    public string? Payload { get; set; }
}

/// <summary>Identifies a graph using both tenant and local graph components.</summary>
public readonly record struct NativeScopeKey(
    long Tenant,
    long Graph
);

/// <summary>Identifies a node using both kind and a bounded native string component.</summary>
public readonly record struct NativeNodeKey(
    int Kind,
    string Local
);

/// <summary>Retains a host value object with a bounded provider string representation.</summary>
public readonly record struct NativeCode(
    string Value
);

/// <summary>Converts the actual mapped value object in ordinary and generated models.</summary>
public sealed class NativeCodeConverter : ValueConverter<NativeCode, string>
{
    /// <summary>Creates the declarative native converter.</summary>
    public NativeCodeConverter() : base(value => value.Value, value => new NativeCode(value)) { }
}

/// <summary>Declares complete composite graph and node identities.</summary>
public sealed class NativeCompositeGraph : GraphAccess<NativeScopeKey, NativeNodeKey> { }

/// <summary>Declares scalar converted node identities.</summary>
public sealed class NativeConvertedGraph : GraphAccess<long, NativeCode> { }

/// <summary>Declares public Guid identities behind long host relationship keys.</summary>
public sealed class NativeJoinedGraph : GraphAccess<long, Guid> { }

/// <summary>A mapped composite graph population.</summary>
public sealed class NativeCompositeInstance : INativeHostEntity
{
    /// <summary>Gets or sets the tenant component.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph component.</summary>
    public long Graph { get; set; }
}

/// <summary>A host node with complete composite scope and canonical components.</summary>
public sealed class NativeCompositeNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the scope tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph identity.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the canonical kind component.</summary>
    public int Kind { get; set; }

    /// <summary>Gets or sets the canonical bounded string component.</summary>
    public string Local { get; set; } = string.Empty;
}

/// <summary>A directed edge retaining every canonical endpoint component.</summary>
public sealed class NativeCompositeEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the scope tenant.</summary>
    public long Tenant { get; set; }

    /// <summary>Gets or sets the local graph identity.</summary>
    public long Graph { get; set; }

    /// <summary>Gets or sets the source kind.</summary>
    public int FromKind { get; set; }

    /// <summary>Gets or sets the source local component.</summary>
    public string FromLocal { get; set; } = string.Empty;

    /// <summary>Gets or sets the target kind.</summary>
    public int ToKind { get; set; }

    /// <summary>Gets or sets the target local component.</summary>
    public string ToLocal { get; set; } = string.Empty;
}

/// <summary>A node whose canonical value object is stored through a native converter.</summary>
public sealed class NativeConvertedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical converted identity.</summary>
    public NativeCode Id { get; set; }
}

/// <summary>A directed edge with converted canonical endpoint values.</summary>
public sealed class NativeConvertedEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph identity.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the canonical source.</summary>
    public NativeCode From { get; set; }

    /// <summary>Gets or sets the canonical target.</summary>
    public NativeCode To { get; set; }
}

/// <summary>A public Guid member with a separate long physical primary key.</summary>
public sealed class NativeJoinedNode : INativeHostEntity
{
    /// <summary>Gets or sets the physical primary key.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the public canonical identity.</summary>
    public Guid PublicId { get; set; }
}

/// <summary>An existing host relationship using physical long foreign keys.</summary>
public sealed class NativeJoinedEdge : INativeHostEntity
{
    /// <summary>Gets or sets the physical edge locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the physical source foreign key.</summary>
    public long FromStorageId { get; set; }

    /// <summary>Gets or sets the physical target foreign key.</summary>
    public long ToStorageId { get; set; }

    /// <summary>Gets or sets the existing source navigation.</summary>
    public NativeJoinedNode Source { get; set; } = null!;

    /// <summary>Gets or sets the existing target navigation.</summary>
    public NativeJoinedNode Target { get; set; } = null!;
}

/// <summary>Declares actual host-owned node population with mapped traversal data.</summary>
public sealed class NativeHostGraph : GraphAccess<long, long> { }

/// <summary>A host node whose identity is mapped from an explicit private backing field.</summary>
public sealed class NativeFieldNode : INativeHostEntity
{
    private long _identity;

    /// <summary>Gets or sets the physical host locator.</summary>
    public long StorageId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Assigns the host field before persistence.</summary>
    public void AssignIdentity(
        long value
    ) => _identity = value;

    /// <summary>Reads the host field for positive fixture verification.</summary>
    public long ReadIdentity() => _identity;
}

/// <summary>An actual host filter dependency selected through a DbSet property.</summary>
public sealed class NativeAccessRule
{
    /// <summary>Gets or sets the independent rule identity.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the tenant permitted to observe the node.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the complete graph scope.</summary>
    public long GraphId { get; set; }

    /// <summary>Gets or sets the permitted canonical node identity.</summary>
    public long NodeId { get; set; }
}
