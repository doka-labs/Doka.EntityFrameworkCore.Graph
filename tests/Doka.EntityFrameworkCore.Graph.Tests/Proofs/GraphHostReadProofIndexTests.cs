namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks that finite proof ranges own qualified, reusable native domain access paths.</summary>
public sealed class GraphHostReadProofIndexTests
{
    /// <summary>Installs the missing dependency path without manufacturing uniqueness or a relationship.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("shadow")]
    [InlineData("unrelated")]
    [InlineData("converted")]
    public void GetService_DependencyDomain_GetsANonuniqueFullPrefix(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var rule = design.FindEntityType(typeof(Rule))!;
        var domain = rule.FindProperty(
            mode is "shadow"
                ? "ShadowScope"
                : nameof(Rule.ScopeId))!;

        var paths = rule
            .GetIndexes()
            .Where(index => index.Properties[0] == domain)
            .ToArray();

        var unrelated = rule
            .GetIndexes()
            .FirstOrDefault(index => index.GetDatabaseName() == "HostUnrelated");

        var foreignKeys = rule
            .GetForeignKeys()
            .ToArray();

        // Assert
        var path = Assert.Single(paths);
        Assert.False(path.IsUnique);
        Assert.Equal([domain], path.Properties);
        Assert.StartsWith(
            "DGIX_",
            path
                .GetDatabaseName());

        Assert.Equal(mode is "shadow", domain.IsShadowProperty());
        Assert.Equal(
            mode is "converted",
            domain.GetTypeMapping()
                .Converter is not null);

        Assert.Equal(mode is "unrelated", unrelated is not null);
        Assert.Empty(foreignKeys);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reuses a longer qualified Host path and preserves its ownership and declaration.</summary>
    [Fact]
    public void FindEntityType_ExistingLongerHostDomainIndex_IsReusedWithoutARedundantGraphIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "existing"));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!;

        var paths = rule
            .GetIndexes()
            .ToArray();

        // Assert
        var path = Assert.Single(paths);
        Assert.Equal(
            "HostDomain",
            path
                .GetDatabaseName());

        Assert.Equal(
            [nameof(Rule.ScopeId), nameof(Rule.Id)],
            path
                .Properties
                .Select(property => property.Name));

        Assert.False(path.IsUnique);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Uses one domain path when two independent definitions declare the same writer projection.</summary>
    [Fact]
    public void GetIndexes_SharedDependencyRequirements_DoNotDuplicateTheSameNativeIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "shared"));

        // Act
        var indexes = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!
            .GetIndexes()
            .ToArray();

        var definitions = GraphModelMapping.GetHostProofIndex(context.Model)
            .Definitions;

        // Assert
        Assert.Equal(2, definitions.Count);
        var index = Assert.Single(indexes);
        Assert.False(index.IsUnique);
        Assert.Equal(
            [nameof(Rule.ScopeId)],
            index
                .Properties
                .Select(property => property.Name));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Fixed all-row domains keep the existing complete primary path without an empty index.</summary>
    [Fact]
    public void FindEntityType_FixedDependency_ReusesItsCompletePhysicalPrimaryLocator()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "fixed"));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!;

        var proof = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions[0]
            .HostReadProofs[0];

        // Assert
        Assert.Empty(proof.Dependencies[0].DomainKey.Properties);
        Assert.Equal([nameof(Rule.Id)], rule.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Empty(rule.GetIndexes());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Equality guards reuse either complete leading-column order and retain ordinary ordered paths.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindEntityType_CompositeDomain_ReusesAQualifiedPermutationOfTheHostPrefix(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureComposite(model, reverse));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(CompositeRule))!;

        var indexes = rule
            .GetIndexes()
            .ToArray();

        var declared = indexes.SingleOrDefault(index => index.GetDatabaseName() == "HostCompositeDomain");

        // Assert
        Assert.Single(indexes);
        Assert.NotNull(declared);
        Assert.Equal(
            reverse
                ? [nameof(CompositeRule.ScopeId), nameof(CompositeRule.TenantId), nameof(CompositeRule.Id)]
                : new[] { nameof(CompositeRule.TenantId), nameof(CompositeRule.ScopeId), nameof(CompositeRule.Id) },
            declared.Properties.Select(property => property.Name));

        Assert.False(declared.IsUnique);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Generated models preserve the installed dependency index and its native provider facts.</summary>
    [Fact]
    public async Task CompileAsync_ActualGeneratedModel_PreservesTheNewDependencyAccessPath()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "missing"));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.HostReadIndexes",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var files = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var modelType = result
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)modelType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var restored = fixture.Create(model: model);
        var actual = restored.Model.FindEntityType(typeof(Rule))!
            .GetIndexes()
            .ToArray();

        var proof = GraphModelMapping
            .GetHostProofIndex(restored.Model)
            .Definitions[0]
            .HostReadProofs[0];

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        var registration = Assert.Single(actual);
        Assert.Equal(
            [nameof(Rule.ScopeId)],
            registration
                .Properties
                .Select(property => property.Name));

        Assert.False(registration.IsUnique);
        Assert.Equal(
            nameof(Rule.ScopeId),
            proof
                .Dependencies[0]
                .DomainKey
                .Properties[0].Name);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure(
        ModelBuilder model,
        string mode
    )
    {
        model
            .Entity<Scope>()
            .ToTable("IndexProofScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Scope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("IndexProofNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Rule>()
            .ToTable("IndexProofRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Rule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (mode is "converted")
        {
            model
                .Entity<Scope>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");

            model
                .Entity<Node>()
                .Property(row => row.ScopeId)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");

            model
                .Entity<Rule>()
                .Property(row => row.ScopeId)
                .HasConversion<string>()
                .HasColumnType("varchar(32)");
        }

        if (mode is "shadow")
        {
            model
                .Entity<Rule>()
                .Property<long>("ShadowScope");
        }

        if (mode is "existing")
        {
            model
                .Entity<Rule>()
                .HasIndex(row => new
                {
                    row.ScopeId,
                    row.Id,
                })
                .HasDatabaseName("HostDomain");
        }

        if (mode is "unrelated")
        {
            model
                .Entity<Rule>()
                .HasIndex(row => new
                {
                    row.Value,
                    row.ScopeId,
                })
                .HasDatabaseName("HostUnrelated");
        }

        model.HasGraph<ProofGraph>(graph => ConfigureGraph(graph, mode));

        if (mode is "shared")
        {
            model.HasGraph<OtherProofGraph>(graph => ConfigureGraph(graph, mode));
        }
    }

    private static void ConfigureGraph<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string mode
    )
        where TGraph : GraphAccess<long, long>, new()
    {
        graph.IsDirected();

        if (mode is "fixed")
        {
            graph.FixedInstance(7L);
            graph.HostNodes<Node>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proofs => proofs
                .Version()
                .Incarnation()
                .ToTable("IndexProofTokens"));

            graph.HasHostReadProof<long>(
                "all-writes",
                proof => proof
                    .FromPrivateInstance()
                    .HostNodes<Node>()
                    .FixedDependency<Rule>());

            return;
        }

        graph.Instances<Scope>(source => source
            .HasGraphKey(row => row.Id)
            .HasVersion(row => row.Revision)
            .HasIncarnation(row => row.Incarnation));

        graph.HostNodes<Node>(node => node
            .HasGraphKey(row => row.ScopeId)
            .HasNodeKey(row => row.Id));

        graph.HasHostReadProof<long>(
            "all-writes",
            proof =>
            {
                proof
                    .FromInstance<Scope>()
                    .HostNodes<Node>();

                if (mode is "shadow")
                {
                    proof.Dependency<Rule>(row => EF.Property<long>(row, "ShadowScope"));
                }
                else
                {
                    proof.Dependency<Rule>(row => row.ScopeId);
                }
            });
    }

    private static void ConfigureComposite(
        ModelBuilder model,
        bool reverse
    )
    {
        model
            .Entity<CompositeScope>()
            .ToTable("IndexCompositeScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.ScopeId,
            });

        model
            .Entity<CompositeRule>()
            .ToTable("IndexCompositeRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeNode>()
            .ToTable("IndexCompositeNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (reverse)
        {
            model
                .Entity<CompositeRule>()
                .HasIndex(row => new
                {
                    row.ScopeId,
                    row.TenantId,
                    row.Id,
                })
                .HasDatabaseName("HostCompositeDomain");
        }
        else
        {
            model
                .Entity<CompositeRule>()
                .HasIndex(row => new
                {
                    row.TenantId,
                    row.ScopeId,
                    row.Id,
                })
                .HasDatabaseName("HostCompositeDomain");
        }

        var shape = GraphKey.Components(
            (Domain key) => new
            {
                key.TenantId,
                key.ScopeId,
            },
            parts => new Domain(parts.TenantId, parts.ScopeId));

        model.HasGraph<CompositeGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CompositeScope>(source => source
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.TenantId,
                        row.ScopeId,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeNode>(node => node
                .HasGraphKey(
                    shape,
                    row => new
                    {
                        row.TenantId,
                        row.ScopeId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<Domain>(
                "all-writes",
                proof => proof
                    .FromInstance<CompositeScope>()
                    .HostNodes<CompositeNode>()
                    .DependencyComponents(
                        shape,
                        (CompositeRule row) => new
                        {
                            row.TenantId,
                            row.ScopeId,
                        }));
        });
    }

    /// <summary>Identifies the first independently bound finite proof graph.</summary>
    public sealed class ProofGraph : GraphAccess<long, long> { }

    /// <summary>Identifies another definition sharing one native dependency path.</summary>
    public sealed class OtherProofGraph : GraphAccess<long, long> { }

    /// <summary>Identifies a complete composite proof domain.</summary>
    public sealed class CompositeGraph : GraphAccess<Domain, long> { }

    /// <summary>Preserves the semantic position of both domain coordinates.</summary>
    public readonly record struct Domain(
        long TenantId,
        long ScopeId
    );

    /// <summary>Owns the existing mapped proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the canonical instance identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its Host-managed version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets its Host-managed lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides an existing selected node source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical instance domain.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Provides an unrelated physical writer root with no automatic foreign-key index.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule
    {
        /// <summary>Gets or sets its physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its explicit writer domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets unrelated Host data.</summary>
        public long Value { get; set; }
    }

    /// <summary>Owns complete composite instance proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeScope
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets its Host-managed version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets its Host-managed lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Provides a complete composite writer domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeRule
    {
        /// <summary>Gets or sets its physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets its local graph coordinate.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Provides a selected node population independently of the explicit dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode
    {
        /// <summary>Gets or sets its physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its tenant coordinate.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets its local graph coordinate.</summary>
        public long ScopeId { get; set; }
    }
}
