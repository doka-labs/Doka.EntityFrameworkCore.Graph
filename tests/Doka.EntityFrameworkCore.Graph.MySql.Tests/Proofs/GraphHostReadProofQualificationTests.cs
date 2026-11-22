namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Checks actual dependency-native facts without claiming host-writer completeness or save authority.
/// </summary>
public sealed class GraphHostReadProofQualificationTests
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

    /// <summary>Compares the captured dependency tuple against the real default Unicode table representation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenConnectionAsync_DependencyDomain_RetainsActualNativeKeyCharsetCollationAndConverter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        var dependency = Assert.Single(
            Assert.Single(definition.HostReadProofs)
                .Dependencies);

        var property = Assert.Single(dependency.DomainKey.Properties);
        var fact = Assert.Single(
            definition.NativeFacts!.Properties,
            item =>
                item.EntityName == dependency.Metadata.Name && item.PropertyName == nameof(NativeRule.ScopeId));

        var connection = context.Database.GetDbConnection();

        // Act
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        SELECT CHARACTER_SET_NAME, COLLATION_NAME, COLUMN_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'HostReadRules' AND COLUMN_NAME = 'ScopeId'
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var found = await reader.ReadAsync(cancellationToken);
        var charset = found
            ? reader.GetString(0)
            : null;

        var collation = found
            ? reader.GetString(1)
            : null;

        var storeType = found
            ? reader.GetString(2)
            : null;

        var nullable = found
            ? reader.GetString(3)
            : null;

        // Assert
        Assert.True(found);
        Assert.Equal("utf8mb4", charset);
        Assert.Equal("utf8mb4_unicode_ci", collation);
        Assert.Equal(fact.Collation, collation);
        Assert.Equal(fact.ColumnType, storeType, ignoreCase: true);
        Assert.Equal("NO", nullable);

        // WHY: An explicit column collation does not prove the inherited model charset.
        // The actual native metadata above independently confirms the installed UTF8 representation.
        Assert.Null(fact.CharacterSet);
        Assert.Equal(typeof(string), fact.ProviderClrType);
        Assert.Equal(
            typeof(string),
            property.Metadata.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Equal(
            "domain-7",
            property.Metadata.GetTypeMapping()
                .Converter!
                .ConvertToProvider(new NativeDomain("domain-7")));

        Assert.Equal(
            nameof(NativeRule.Id),
            Assert.Single(dependency.PhysicalLocator)
                .Name);

        Assert.Contains(
            definition.NativeFacts.Indexes,
            index => index.EntityName == dependency.Metadata.Name
                && index.IsPrincipalKey
                && index.Properties.SequenceEqual(new[] { nameof(NativeRule.Id) }));

        Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(dependency.Metadata)!.DomainBindings);
    }

    /// <summary>Rejects a dependency that would compare its domain with different native text semantics.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_IncompatibleDependencyDomainCollation_IsNotQualified(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _fixture.CreateDatabaseAsync(
                target,
                model => Configure(model, incompatibleCollation: true),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
    }

    private static void Configure(
        ModelBuilder model,
        bool incompatibleCollation = false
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

    /// <summary>Checks retained server producers against actual generated DDL and installed native columns.</summary>
    [Theory]
    [MemberData(nameof(CreationTargets))]
    public async Task GenerateCreateScript_RetainedCreationFacts_MatchActualNativeIdentityDefaultAndComputedColumns(
        string target,
        bool sqlDefault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureNativeCreation(model, sqlDefault),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var descriptor = GraphModelMapping.Get(context.Model, typeof(NativeCreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(NativeCreationNode));
        var properties = source.CreationProperties.ToDictionary(item => item.Property.Name, StringComparer.Ordinal);
        var columns = new Dictionary<string, (string Extra, string? Default, string? Computed)>(StringComparer.Ordinal);

        // Act
        var script = context.Database.GenerateCreateScript();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT COLUMN_NAME, EXTRA, COLUMN_DEFAULT, GENERATION_EXPRESSION FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeCreationNodes' ORDER BY ORDINAL_POSITION
        """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(
                reader.GetString(0),
                (reader.GetString(1),
                    reader.IsDBNull(2)
                        ? null
                        : reader.GetString(2), reader.IsDBNull(3)
                        ? null
                        : reader.GetString(3)));
        }

        // Assert
        Assert.Contains("AUTO_INCREMENT", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("server-text", script, StringComparison.Ordinal);
        Assert.Contains("GENERATED", script, StringComparison.OrdinalIgnoreCase);
        Assert.True(properties[nameof(NativeCreationNode.StorageId)].NativeCreation.IsServerIdentity);
        Assert.True(properties[nameof(NativeCreationNode.StorageId)].CanOmitForNativeInsert);
        Assert.Contains(
            "auto_increment",
            columns[nameof(NativeCreationNode.StorageId)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(GraphCreationValueSource.Data, properties[nameof(NativeCreationNode.Text)].ValueSource);
        Assert.True(properties[nameof(NativeCreationNode.Text)].NativeCreation.HasServerDefault);
        Assert.False(properties[nameof(NativeCreationNode.Text)].Property.IsNullable);
        Assert.True(properties[nameof(NativeCreationNode.Text)].CanOmitForNativeInsert);
        Assert.True(properties[nameof(NativeCreationNode.Text)].CanAssignForNativeInsert);
        Assert.Contains("server-text", columns[nameof(NativeCreationNode.Text)].Default!, StringComparison.Ordinal);
        Assert.True(properties[nameof(NativeCreationNode.Computed)].NativeCreation.IsComputed);
        Assert.False(properties[nameof(NativeCreationNode.Computed)].NativeCreation.HasServerDefault);
        Assert.True(properties[nameof(NativeCreationNode.Computed)].CanOmitForNativeInsert);
        Assert.False(properties[nameof(NativeCreationNode.Computed)].CanAssignForNativeInsert);
        Assert.Contains(
            "GENERATED",
            columns[nameof(NativeCreationNode.Computed)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal("1", columns[nameof(NativeCreationNode.Computed)].Computed);
        Assert.False(properties[nameof(NativeCreationNode.ClientId)].NativeCreation.IsServerIdentity);
        Assert.False(properties[nameof(NativeCreationNode.ClientId)].CanOmitForNativeInsert);
        Assert.DoesNotContain(
            "auto_increment",
            columns[nameof(NativeCreationNode.ClientId)].Extra,
            StringComparison.OrdinalIgnoreCase);

        Assert.Null(columns[nameof(NativeCreationNode.ClientId)].Default);
        Assert.Empty(descriptor.HostReadProofs);
        Assert.Equal(GraphManifest.StorageFormat, descriptor.StorageShape!.Format);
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
    public sealed class NativeCoverageGraph : GraphAccess<NativeDomain, long> { }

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
    public sealed class NativeCreationGraph : GraphAccess<long, long> { }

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
