namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Checks actual dependency-native facts without claiming host-writer completeness or save authority.
/// </summary>
public sealed partial class GraphHostReadProofQualificationTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the shared Testcontainers server and isolated owned database fixture.</summary>
    /// <param name="fixture">The native database owner.</param>
    public GraphHostReadProofQualificationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static void Configure(
        ModelBuilder model,
        bool incompatibleCollation = false
    )
    {
        ConfigureTables(model, incompatibleCollation);
        model.HasGraph<NativeCoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<NativeScope>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<NativeParticipant>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Rules.Any(rule => rule.Enabled)));

            graph.HasHostReadProof<NativeDomain>(
                "native-rule-admission",
                proof => proof
                    .FromInstance<NativeScope>()
                    .HostNodes<NativeParticipant>()
                    .Dependency<NativeRule>(rule => rule.ScopeId));
        });
    }

    private static void ConfigureTables(
        ModelBuilder model,
        bool incompatibleCollation
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var converter = new ValueConverter<NativeDomain, string>(
            value => value.Value,
            value => new NativeDomain(value));

        model
            .Entity<NativeScope>()
            .ToTable("HostReadScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeScope>()
            .Property(row => row.Id)
            .HasConversion(converter)
            .HasMaxLength(64)
            .HasColumnType("varchar(64)")
            .UseCollation("utf8mb4_unicode_ci")
            .ValueGeneratedNever();

        model
            .Entity<NativeParticipant>()
            .ToTable("HostReadNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeParticipant>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeParticipant>()
            .Property(row => row.ScopeId)
            .HasConversion(converter)
            .HasMaxLength(64)
            .HasColumnType("varchar(64)")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<NativeParticipant>()
            .HasAlternateKey(row => new
            {
                row.ScopeId,
                row.Id,
            });

        model
            .Entity<NativeRule>()
            .ToTable("HostReadRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeRule>()
            .Property(row => row.ScopeId)
            .HasConversion(converter)
            .HasMaxLength(64)
            .HasColumnType("varchar(64)")
            .UseCollation(
                incompatibleCollation
                    ? "utf8mb4_bin"
                    : "utf8mb4_unicode_ci");

        model
            .Entity<NativeRule>()
            .HasOne<NativeParticipant>()
            .WithMany(row => row.Rules)
            .HasForeignKey(row => new
            {
                row.ScopeId,
                row.NodeId,
            })
            .HasPrincipalKey(row => new
            {
                row.ScopeId,
                row.Id,
            });
    }

    /// <summary>Enumerates both actual server-default forms over the selected isolated native targets.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> CreationTargets()
    {
        var targets = MariaDbTarget.Selected();

        // WHY: Preserve the selected native target list order when generating the fixture cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            yield return new TheoryDataRow<string, bool>(targets[index].Alias, false);
            yield return new TheoryDataRow<string, bool>(targets[index].Alias, true);
        }
    }

    private static void ConfigureNativeCreation(
        ModelBuilder model,
        bool sqlDefault
    )
    {
        model
            .Entity<NativeCreationScope>()
            .ToTable("NativeCreationScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeCreationScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeCreationNode>()
            .ToTable("NativeCreationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeCreationNode>()
            .Property(row => row.StorageId)
            .HasMySqlValueGenerationStrategy(MySqlValueGenerationStrategy.AutoIncrement);

        model
            .Entity<NativeCreationNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeCreationNode>()
            .Property(row => row.ClientId)
            .ValueGeneratedOnAdd();

        model
            .Entity<NativeCreationNode>()
            .Property(row => row.Computed)
            .HasComputedColumnSql("1");

        var text = model
            .Entity<NativeCreationNode>()
            .Property(row => row.Text)
            .IsRequired()
            .HasMaxLength(64);

        if (sqlDefault)
        {
            text.HasDefaultValueSql("'server-text'");
        }
        else
        {
            text.HasDefaultValue("server-text");
        }

        model.HasGraph<NativeCreationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<NativeCreationScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeCreationNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id)
                .HasData(new GraphData<string?>("text"), data => data.Value(row => row.Text)));
        });
    }

    /// <summary>Preserves a typed canonical key while mapping its native Unicode scalar representation.</summary>
    /// <param name="Value">The complete canonical instance identifier.</param>
    public readonly record struct NativeDomain(string Value);

    /// <summary>Names the native finite-coverage graph.</summary>
    public sealed class NativeCoverageGraph : GraphAccess<NativeDomain, long>;

    /// <summary>Owns the existing host proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NativeScope
    {
        /// <summary>Gets or sets the complete domain identity.</summary>
        public NativeDomain Id { get; set; }

        /// <summary>Gets or sets the host revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the host incarnation.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Exposes the existing relational participation predicate.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NativeParticipant
    {
        /// <summary>Gets or sets the native node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph domain.</summary>
        public NativeDomain ScopeId { get; set; }

        /// <summary>Gets or sets the related dependency rows.</summary>
        public List<NativeRule> Rules { get; set; } = [];
    }

    /// <summary>Represents an exact finite native writer root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NativeRule
    {
        /// <summary>Gets or sets the physical generated writer address.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the domain projection retained for original/current capture.</summary>
        public NativeDomain ScopeId { get; set; }

        /// <summary>Gets or sets the scoped participation foreign key.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets the host admission condition.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Provides a no-proof native default and identity qualification model.</summary>
    public sealed class NativeCreationGraph : GraphAccess<long, long>;

    /// <summary>Owns the normal native graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NativeCreationScope
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Exposes real distinct database and client creation strategies.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NativeCreationNode
    {
        /// <summary>Gets or sets the server-generated physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the canonical graph identity.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the client-only generated destination.</summary>
        public Guid ClientId { get; set; }

        /// <summary>Gets or sets the computed destination.</summary>
        public long Computed { get; set; }

        /// <summary>Gets or sets the explicit Data destination with a real server default.</summary>
        public string? Text { get; set; }
    }
}
