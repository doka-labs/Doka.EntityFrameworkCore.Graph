namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Admits a Host index as an ordered full-value key only when no native option changes its contents.</summary>
public sealed class GraphNativeIndexOptionTests
{
    private static readonly int[] s_zeroPrefix = [0];
    private static readonly int[] s_prefix = [8];

    public static TheoryData<string, string?, object?, bool, bool> Options() => new()
    {
        { "plain", null, null, true, false },
        { "filtered", RelationalAnnotationNames.Filter, "`Code` <> ''", false, true },
        { "zero-prefix", "Doka:MySql:IndexPrefixLength", s_zeroPrefix, true, false },
        { "prefix", "Doka:MySql:IndexPrefixLength", s_prefix, false, true },
        { "fulltext", "Doka:MySql:FullTextIndex", true, false, true },
        { "fulltext-off", "Doka:MySql:FullTextIndex", false, true, false },
        { "graph-owned", "Doka:Graph:Probe", "owner", true, false },
        { "unknown-provider", "Doka:MySql:Probe", "value", false, true },
        { "unknown-relational", "Relational:Probe", "value", false, true },
        { "documentation", "Docs:Note", "documented", true, false },
    };

    /// <summary>
    /// A filter, a non-zero prefix length, a FULLTEXT option and unknown provider or
    /// relational annotations make a Host index unusable as an ordinary full-value key; Graph and documentation
    /// annotations and disabled options keep it usable.
    /// </summary>
    [Theory]
    [MemberData(nameof(Options))]
    public void Index_HostIndexOption_DecidesWhetherTheIndexIsAnOrderedFullValueKey(
        string scenario,
        string? annotation,
        object? value,
        bool ordered,
        bool unsupported
    )
    {
        // Arrange
        using var context = CreateContext(
            "varchar(32)",
            "InnoDB",
            index =>
            {
                if (annotation is not null)
                {
                    index.HasAnnotation(annotation, value);
                }
            });

        // Act
        var facts = HostIndex(context);

        // Assert
        Assert.True(ordered == facts.SupportsLeftPrefix, scenario);
        Assert.Equal(unsupported, facts.HasUnsupportedOptions);
        Assert.Equal(
            ordered
                ? null
                : "The native annotation '" + annotation + "' does not prove an ordinary full-value key.",
            facts.Reason);
    }

    /// <summary>An InnoDB table orders its index as a B-tree; a MyISAM table is not proven to.</summary>
    [Theory]
    [InlineData("InnoDB", true)]
    [InlineData("MyISAM", false)]
    public void Index_StorageEngine_DecidesOrderedAccess(
        string engine,
        bool ordered
    )
    {
        // Arrange
        using var context = CreateContext("varchar(32)", engine, _ => { });

        // Act
        var facts = HostIndex(context);

        // Assert
        Assert.Equal(ordered, facts.SupportsLeftPrefix);
        Assert.False(facts.HasUnsupportedOptions);
        Assert.Equal(
            ordered
                ? null
                : "The native engine and complete finite key width do not establish B-tree ordered access.",
            facts.Reason);
    }

    private static GraphNativeIndexFacts HostIndex(
        NativeContext context
    ) => GraphBinding
        .Create(context, typeof(OptionGraph))
        .Descriptor
        .NativeFacts!
        .Indexes
        .Single(index => !index.IsPrincipalKey
            && index.EntityName == typeof(OptionNode).FullName
            && index.Properties.SequenceEqual([nameof(OptionNode.Code)])
            && index.Name.Contains("IX_OptionProbe", StringComparison.Ordinal));

    private static NativeContext CreateContext(
        string columnType,
        string engine,
        Action<IndexBuilder<OptionNode>> configureIndex
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=IndexOptions;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new OfflineConnectionGuard())
            .Options;

        return new NativeContext(options)
        {
            Configuration = model =>
            {
                var node = model
                    .Entity<OptionNode>()
                    .ToTable("OptionNodes")
                    .UseStorageEngine(engine);

                node.HasKey(row => row.Id);
                node
                    .Property(row => row.Code)
                    .HasColumnType(columnType)
                    .UseCollation("utf8mb4_bin");

                configureIndex(
                    node
                        .HasIndex(row => row.Code)
                        .HasDatabaseName("IX_OptionProbe"));

                var edge = model
                    .Entity<OptionEdge>()
                    .ToTable("OptionEdges")
                    .UseStorageEngine(engine);

                edge.HasKey(row => row.Id);
                edge
                    .Property(row => row.From)
                    .HasColumnType(columnType)
                    .UseCollation("utf8mb4_bin");

                edge
                    .Property(row => row.To)
                    .HasColumnType(columnType)
                    .UseCollation("utf8mb4_bin");

                model.HasGraph<OptionGraph>(graph =>
                {
                    graph
                        .HasIdentity("index.options")
                        .IsDirected()
                        .FixedInstance(7L);

                    graph.Nodes<OptionNode>(source => source.HasNodeKey(row => row.Code));
                    graph.Edges<OptionEdge>(source => source
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To));
                });
            },
            EngineVersion = new Version(12, 3, 3),
        };
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionGraph : GraphAccess<long, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionNode
    {
        public long Id { get; set; }
        public string Code { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OptionEdge
    {
        public long Id { get; set; }
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
    }
}
