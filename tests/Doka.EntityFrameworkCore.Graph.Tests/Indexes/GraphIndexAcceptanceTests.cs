namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesFirstSecondKind = ["First", "Second", "Kind"];
    private static readonly string[] s_namesFromId = ["FromId"];
    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesGraphIdEdgeIdFromUtc = ["GraphId", "EdgeId", "FromUtc"];
    private static readonly string[] s_namesGraphIdFromId = ["GraphId", "FromId"];
    private static readonly string[] s_namesGraphIdFromIdToId = ["GraphId", "FromId", "ToId"];
    private static readonly string[] s_namesGraphIdId = ["GraphId", "Id"];
    private static readonly string[] s_namesGraphIdRankId = ["GraphId", "Rank", "Id"];
    private static readonly string[] s_namesGraphIdRuleIdFromUtc = ["GraphId", "RuleId", "FromUtc"];
    private static readonly string[] s_namesGraphIdToId = ["GraphId", "ToId"];
    private static readonly string[] s_namesGraphIdToIdFromId = ["GraphId", "ToId", "FromId"];
    private static readonly string[] s_namesNote = ["Note"];

    private static readonly string[] s_namesTenantIdSourceIdFirstSecondKind =
    [
        "TenantId", "SourceId", "First", "Second", "Kind",
    ];

    private static readonly string[] s_namesTenantIdSourceIdFromStorageId = ["TenantId", "SourceId", "FromStorageId"];

    private static readonly string[] s_namesTenantIdSourceIdKindFromLocalIdTargetKindToLocalId =
    [
        "TenantId", "SourceId", "Kind", "FromLocalId", "TargetKind", "ToLocalId",
    ];

    private static readonly string[] s_namesTenantIdSourceIdPublicId = ["TenantId", "SourceId", "PublicId"];
    private static readonly string[] s_namesTenantIdSourceIdStorageId = ["TenantId", "SourceId", "StorageId"];
    private static readonly string[] s_namesTenantIdSourceIdToStorageId = ["TenantId", "SourceId", "ToStorageId"];
    private static readonly string[] s_namesToStorageId = ["ToStorageId"];

    private readonly ITestOutputHelper _output;

    public GraphIndexAcceptanceTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    private static void ConfigureOptionalOrder(
        ModelBuilder model,
        string storeType,
        bool filtered
    )
    {
        var entity = model
            .Entity<OptionalOrderNode>()
            .ToTable("OptionalOrderNodes")
            .UseStorageEngine("InnoDB");

        entity.HasKey(row => row.StorageId);
        entity
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        entity
            .Property(row => row.Key)
            .IsRequired()
            .HasColumnType(storeType);

        model.HasGraph<OptionalOrderGraph>(graph =>
        {
            graph
                .FixedInstance(7L)
                .IsDirected();

            graph.Nodes<OptionalOrderNode>(node =>
            {
                node.HasNodeKey(row => row.Key);

                if (filtered)
                {
                    node.WhereSource(row => row.StorageId > 0);
                }
            });
        });
    }

    private static IEnumerable<string> Names(
        IEnumerable<IReadOnlyProperty> properties
    ) => properties.Select(property => property.Name);

    /// <summary>Defines an ordinary order over either a bounded or an explicitly unbounded domain.</summary>
    public sealed class OptionalOrderGraph : GraphAccess<long, string>;

    /// <summary>Separates a finite physical identity from its complete canonical graph coordinate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionalOrderNode
    {
        /// <summary>Gets or sets the exact physical source identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete native canonical identity.</summary>
        public string Key { get; set; } = string.Empty;
    }
}
