namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises finite coverage binding without executing a database operation or minting a permit.</summary>
public sealed class GraphHostReadProofMappingTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly long[] s_keys13And17 = [13L, 17L];
    private static readonly long[] s_keys7And11 = [7L, 11L];

    internal static readonly byte[] StructuralFixedKey = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

    /// <summary>Proves that the actual model index contains complete dependency metadata before typed access.</summary>
    [Theory]
    [InlineData("host")]
    [InlineData("mixed")]
    [InlineData("private")]
    [InlineData("global")]
    [InlineData("fixed")]
    [InlineData("fixed-literal")]
    [InlineData("mixed-global")]
    [InlineData("mixed-global-reverse")]
    [InlineData("private-split")]
    public void GetHostProofIndex_ExistingComponentOwnersAndFiniteDependencyInventory_AreBoundBeforeTypedAccess(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = Assert.Single(index.Definitions);
        var proof = Assert.Single(definition.HostReadProofs);
        var dependency = Assert.Single(proof.Dependencies);
        var selection = index.Find(context.Model.FindEntityType(typeof(CoverageRule))!)!;

        // Assert
        Assert.Equal("rule-admission", proof.Name);
        Assert.Equal(typeof(long), proof.DomainKeyType);
        Assert.Equal(mode is "global" or "fixed" or "fixed-literal", proof.PrivateOwner);
        Assert.Equal(mode is "global" or "fixed" or "fixed-literal", proof.OwnerPath is null);
        Assert.Same(
            proof.OwnerPath is null
                ? null
                : definition.Sources.Single(source => source.Path == proof.OwnerPath),
            proof.OwnerSource);

        Assert.Same(definition.PrivateInstanceProofs, proof.DefinitionPrivateProofs);
        Assert.Same(
            proof.OwnerSource?.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.Version),
            proof.HostVersion);

        Assert.Same(
            proof.OwnerSource?.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.Incarnation),
            proof.HostIncarnation);

        Assert.NotNull(proof.VersionOwner);
        Assert.NotNull(proof.IncarnationOwner);
        Assert.Equal(
            mode is "private" or "private-split",
            proof.VersionOwner.PrivateProofs is not null
            && proof.VersionOwner.SourcePath == proof.OwnerPath
            && proof.OwnerPath is not null);

        Assert.Equal(
            mode is "mixed-global" or "private-split" or "global" or "fixed" or "fixed-literal",
            proof.IncarnationOwner.PrivateProofs is not null && proof.IncarnationOwner.SourcePath is null);

        Assert.Equal(typeof(CoverageRule), dependency.Metadata.ClrType);
        if (mode is "fixed" or "fixed-literal")
        {
            Assert.Empty(dependency.DomainKey.Properties);
            Assert.Equal(
                7L,
                Assert.Single(dependency.DomainKey.Components)
                    .Literal!.Value);
        }
        else
        {
            Assert.Equal(
                nameof(CoverageRule.ScopeId),
                Assert.Single(dependency.DomainKey.Properties)
                    .Name);
        }

        Assert.Equal(
            nameof(CoverageRule.Id),
            Assert.Single(dependency.PhysicalLocator)
                .Name);

        Assert.Equal(
            dependency
                .Metadata
                .GetProperties()
                .Count(),
            dependency.WriteProperties.Count);

        Assert.Same(
            dependency,
            Assert.Single(selection.DomainBindings)
                .Dependency);

        Assert.All(selection.DomainBindings[0].Properties, pair => Assert.Same(pair.Key, pair.Value));
        Assert.Equal(
            GraphSourceKind.HostNode,
            Assert.Single(definition.Sources, source => proof.SourcePaths.Contains(source.Path))
                .Kind);

        Assert.Equal(GraphManifest.StorageFormat, definition.StorageShape!.Format);
        Assert.Same(index, GraphModelMapping.GetHostProofIndex(context.Model));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Rejects incomplete ownership, foreign domains and selectors that do not name existing sources.
    /// </summary>
    [Theory]
    [InlineData("missing-version")]
    [InlineData("missing-incarnation")]
    [InlineData("no-owner")]
    [InlineData("wrong-kind")]
    [InlineData("wrong-domain")]
    [InlineData("wrong-root")]
    [InlineData("missing-domain")]
    [InlineData("fixed-row-domain")]
    [InlineData("duplicate-private")]
    public void GraphHostReadProofMapping_IncompleteOrForeignCoverage_NeverBecomesAFiniteProof(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Uses a single actual mapped projection for both old and current update-entry property views.</summary>
    [Fact]
    public void DetectChanges_Domain_MoveReadsOneBoundPropertyThroughBothUpdateEntryViews()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));
        var rule = new CoverageRule
        {
            Id = 17,
            ScopeId = 7,
            NodeId = 3,
        };

        context.Attach(rule);
        var binding = Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(context.Model.FindEntityType(typeof(CoverageRule))!)!.DomainBindings);

        var domain = Assert.Single(binding.Dependency.DomainKey.Properties)
            .Metadata;

        var entry = context
            .GetService<IUpdateAdapterFactory>()
            .Create()
            .Entries
            .Single();

        // Act
        rule.ScopeId = 11;
        context.ChangeTracker.DetectChanges();
        var original = entry.GetOriginalValue(binding.Properties[domain]);
        var current = entry.GetCurrentValue(binding.Properties[domain]);

        // Assert
        Assert.Equal(7L, original);
        Assert.Equal(11L, current);
        Assert.Single(binding.Dependency.DomainKey.Properties);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Retains distinct projections on one root and coalesces exact repeats before index publication.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_OneWriterRoot_KeepsBothOriginalAndCurrentDomainProjections(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureMultiDomain(model, reverse));
        var rule = new MultiDomainRule
        {
            Id = 23,
            SourceScopeId = 7,
            TargetScopeId = 11,
        };

        context.Attach(rule);
        var entry = context
            .GetService<IUpdateAdapterFactory>()
            .Create()
            .Entries
            .Single();

        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var bindings = index.Find(entry.EntityType)!.DomainBindings;

        // Act
        rule.SourceScopeId = 13;
        rule.TargetScopeId = 17;
        context.ChangeTracker.DetectChanges();
        var original = bindings
            .Select(binding => (long)entry.GetOriginalValue(
                binding.Properties[
                    binding.Dependency.DomainKey.Properties.Single()
                        .Metadata])!)
            .Order()
            .ToArray();

        var current = bindings
            .Select(binding => (long)entry.GetCurrentValue(
                binding.Properties[
                    binding.Dependency.DomainKey.Properties.Single()
                        .Metadata])!)
            .Order()
            .ToArray();

        // Assert
        Assert.Equal(2, bindings.Count);
        Assert.Equal(
            2,
            Assert
                .Single(index.Definitions)
                .HostReadProofs[0].Dependencies
                .Count);

        Assert.All(bindings, binding => Assert.Same(entry.EntityType, binding.Dependency.Metadata));
        Assert.Equal(s_keys7And11, original);
        Assert.Equal(s_keys13And17, current);
        Assert.Equal(
            new[] { nameof(MultiDomainRule.SourceScopeId), nameof(MultiDomainRule.TargetScopeId) },
            bindings
                .Select(binding => binding.Dependency.DomainKey.Properties.Single()
                    .Name)
                .Order(StringComparer.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureMultiDomain(
        ModelBuilder model,
        bool reverse = false
    )
    {
        model
            .Entity<CoverageScope>()
            .ToTable("MultiDomainScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("MultiDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<MultiDomainRule>()
            .ToTable("MultiDomainRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<MultiDomainRule>()
            .HasOne<CoverageScope>()
            .WithMany()
            .HasForeignKey(row => row.SourceScopeId);

        model
            .Entity<MultiDomainRule>()
            .HasOne<CoverageScope>()
            .WithMany()
            .HasForeignKey(row => row.TargetScopeId);

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CoverageScope>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CoverageNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>("both-domains", proof => ConfigureProof(proof, reverse));
        });

        // WHY: Reversing an equivalent named declaration must preserve the same finite set,
        // while repeated bindings inside each callback remain idempotent.
        model.HasGraph<CoverageGraph>(graph => graph.HasHostReadProof<long>(
            "both-domains",
            proof => ConfigureProof(proof, !reverse)));

        static void ConfigureProof(
            GraphHostReadProofBuilder<long> proof,
            bool reversed
        )
        {
            proof
                .FromInstance<CoverageScope>()
                .HostNodes<CoverageNode>();

            if (reversed)
            {
                proof
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId)
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId)
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId);
            }
            else
            {
                proof
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId)
                    .Dependency<MultiDomainRule>(row => row.TargetScopeId)
                    .Dependency<MultiDomainRule>(row => row.SourceScopeId);
            }
        }
    }

    /// <summary>Equivalent repeated declarations share one immutable record, while conflicts roll back.</summary>
    [Fact]
    public void GetHostProofIndex_RepeatedEquivalentDeclarations_AreIdempotentAndConflictsAreAtomic()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? conflict = null;
        using var context = fixture.Create(model =>
        {
            Configure(model);
            model.HasGraph<CoverageGraph>(graph => DeclareProof(graph, "host"));
            conflict = Record.Exception(() => model.HasGraph<CoverageGraph>(graph =>
                graph.HasHostReadProof<long>(
                    "rule-admission",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .Nodes<CoverageNode>()
                        .Dependency<CoverageRule>(rule => rule.ScopeId))));
        });

        // Act
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        // Assert
        Assert.IsType<InvalidOperationException>(conflict);
        var singleProof = Assert.Single(definition.HostReadProofs);
        Assert.StartsWith(
            "HostNode:",
            Assert.Single(singleProof.SourcePaths),
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves the disabled proof path under the current complete manifest grammar.</summary>
    [Fact]
    public void GetHostProofIndex_UnselectedCoverage_AddsNoIndexOrManifestFeature()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "disabled"));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Same(GraphHostProofModelIndex.Empty, index);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves native fact selection across unselected coverage variants.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Descriptor_AbsentCoverage_KeepsNativeFactsAndManifestBytes(
        int version
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => ConfigureLegacyProjection(model, version, false));
        using var changed = fixture.Create(model =>
        {
            ConfigureLegacyProjection(model, version, version != 2);
            model.HasGraph<ProjectionGraph>(_ => { });
        });

        // Act
        var first = OfflineModelFixture.Descriptor<ProjectionGraph>(baseline);
        var second = OfflineModelFixture.Descriptor<ProjectionGraph>(changed);
        var firstManifest = (string)baseline.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var secondManifest = (string)changed.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(firstManifest);
        var targetName = changed.Model.FindEntityType(typeof(ProjectionTarget))!.Name;

        // Assert
        Assert.NotSame(baseline.Model, changed.Model);
        Assert.Empty(first.HostReadProofs);
        Assert.Empty(second.HostReadProofs);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(Encoding.UTF8.GetBytes(firstManifest), Encoding.UTF8.GetBytes(secondManifest));
        Assert.Contains(first.NativeFacts!.Properties, property => property.EntityName == targetName);
        Assert.DoesNotContain(first.NativeFacts.Indexes, index => index.EntityName == targetName);
        Assert.DoesNotContain(second.NativeFacts!.Indexes, index => index.EntityName == targetName);
        Assert.Equal(first.NativeFacts.Properties, second.NativeFacts.Properties);

        // WHY: Record equality compares nested ReadOnlyCollection instances by reference.
        // Serializing the actual records compares every scalar flag and complete ordered array structurally.
        Assert.Equal(
            JsonSerializer.Serialize(first.NativeFacts.Indexes),
            JsonSerializer.Serialize(second.NativeFacts.Indexes));

        Assert.Equal(
            version != 2,
            changed.Model.FindEntityType(typeof(ProjectionTarget))!
                .GetIndexes()
                .Any(index => index.Name == "HostProjectionLookup"));

        var saveIndex = GraphModelMapping.GetHostProofIndex(changed.Model);

        if (version == 2)
        {
            // WHY: This legacy byte fixture explicitly maps adjacency. Its writer selection
            // now exists independently of optional Host proofs; serialized facts stay identical.
            Assert.Same(second, Assert.Single(saveIndex.Definitions));
            Assert.NotEmpty(saveIndex.Entities.SelectMany(entity => entity.AdjacencyBindings));
            Assert.All(saveIndex.Entities, entity => Assert.Empty(entity.DomainBindings));
        }
        else
        {
            Assert.Same(GraphHostProofModelIndex.Empty, saveIndex);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void ConfigureLegacyProjection(
        ModelBuilder model,
        int version,
        bool extraHostIndex
    )
    {
        model
            .Entity<BasicScope>()
            .ToTable("LegacyProjectionScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ProjectionParticipation>()
            .ToTable("LegacyProjectionRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ProjectionTarget>()
            .ToTable("LegacyProjectionTargets")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        // WHY: This is an absent-feature byte control; real provider identities now select creation profile v5.
        model
            .Entity<BasicScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProjectionParticipation>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ProjectionTarget>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ProjectionParticipation>()
            .HasOne(row => row.Entity)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.TargetId,
            })
            .HasPrincipalKey(row => new
            {
                row.PartitionId,
                row.StorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        if (extraHostIndex)
        {
            model
                .Entity<ProjectionTarget>()
                .HasIndex(
                    row => new
                    {
                        row.PartitionId,
                        row.StorageId,
                    },
                    "HostProjectionLookup");
        }

        if (version == 3)
        {
            model
                .Entity<BasicScope>()
                .Property(row => row.Id)
                .Metadata
                .SetValueComparer(
                    new ValueComparer<Guid>(
                        (left, right) => left == right,
                        value => value.GetHashCode(),
                        value => value));
        }

        model.HasGraph<ProjectionGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<ProjectionParticipation>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasEntity(row => row.Entity));

            if (version == 2)
            {
                graph.Adjacency(storage => storage.ToTables("LegacyProjectionAdj"));
            }
        });
    }

    /// <summary>Keeps the published reverse map and coverage collections immutable.</summary>
    [Fact]
    public void Clear_PublishedCoverageAnd_ReverseBindingsExposeNoMutableCollections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        var proof = Assert.Single(definition.HostReadProofs);
        var binding = Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(context.Model.FindEntityType(typeof(CoverageRule))!)!.DomainBindings);

        // Act
        var proofMutation =
            Record.Exception(() => ((IList<GraphHostReadProofDescriptor>)definition.HostReadProofs).Clear());

        var pathMutation = Record.Exception(() => ((IList<string>)proof.SourcePaths).Clear());
        var slotMutation = Record.Exception(() => ((IDictionary<IProperty, IProperty>)binding.Properties).Clear());

        // Assert
        Assert.IsType<NotSupportedException>(proofMutation);
        Assert.IsType<NotSupportedException>(pathMutation);
        Assert.IsType<NotSupportedException>(slotMutation);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Resolves explicitly named shared roots and never guesses between identical CLR types.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetHostProofIndex_SharedDependencyRoots_RequireTheExactSelectedEfName(
        bool named
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureShared(model, named));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        if (named)
        {
            Assert.Null(failure);
            var index = GraphModelMapping.GetHostProofIndex(context.Model);
            Assert.NotNull(index.Find(context.Model.FindEntityType("CoverageRulesA")!));
            Assert.Null(index.Find(context.Model.FindEntityType("CoverageRulesB")!));
            Assert.Equal(
                "CoverageRulesA",
                Assert.Single(
                        Assert
                            .Single(index.Definitions)
                            .HostReadProofs[0].Dependencies)
                    .Metadata.Name);
        }
        else
        {
            Assert.IsType<GraphMappingException>(failure);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Resolves explicit actual names even when existing roles used their ordinary implicit root overload.
    /// </summary>
    [Fact]
    public void Single_ExplicitActualEfRootNames_ReferenceExistingImplicitSourcePaths()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model);
            model.HasGraph<CoverageGraph>(graph => graph.HasHostReadProof<long>(
                "explicit-roots",
                proof => proof
                    .FromInstance<CoverageScope>(typeof(CoverageScope).FullName)
                    .HostNodes<CoverageNode>(typeof(CoverageNode).FullName)
                    .Dependency<CoverageRule>(row => row.ScopeId)));
        });

        // Act
        var definition = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single();

        var explicitProof = definition.HostReadProofs.Single(proof => proof.Name == "explicit-roots");
        var implicitProof = definition.HostReadProofs.Single(proof => proof.Name == "rule-admission");

        // Assert
        Assert.Same(implicitProof.OwnerSource, explicitProof.OwnerSource);
        Assert.Equal(implicitProof.SourcePaths, explicitProof.SourcePaths);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Resolves a named shared source without broadening coverage to another root with the same CLR type.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetHostProofIndex_SharedSourceSelection_UsesActualRootIdentityAndRequiresAName(
        bool named
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<CoverageScope>()
                .ToTable("NamedSourceScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageScope>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .SharedTypeEntity<CoverageNode>("CoverageNodesA")
                .ToTable("NamedSourceNodesA")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .SharedTypeEntity<CoverageNode>("CoverageNodesA")
                .Ignore(row => row.Rules);

            model
                .SharedTypeEntity<CoverageNode>("CoverageNodesB")
                .ToTable("NamedSourceNodesB")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .SharedTypeEntity<CoverageNode>("CoverageNodesB")
                .Ignore(row => row.Rules);

            model.HasGraph<CoverageGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));

                graph.HostNodes<CoverageNode>(
                    "CoverageNodesA",
                    node => node
                        .HasGraphKey(row => row.ScopeId)
                        .HasNodeKey(row => row.Id));

                graph.HostNodes<CoverageNode>(
                    "CoverageNodesB",
                    node => node
                        .HasGraphKey(row => row.ScopeId)
                        .HasNodeKey(row => row.Id));

                graph.HasHostReadProof<long>(
                    "named-source",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .HostNodes<CoverageNode>(
                            named
                                ? "CoverageNodesA"
                                : null));
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        if (named)
        {
            Assert.Null(failure);
            var definition = GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Definitions
                .Single();

            var path = Assert.Single(
                Assert.Single(definition.HostReadProofs)
                    .SourcePaths);

            Assert.Equal(
                "CoverageNodesA",
                Assert.Single(definition.Sources, source => source.Path == path)
                    .Metadata.Name);
        }
        else
        {
            Assert.IsType<GraphMappingException>(failure);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Normalizes a declared domain permutation through the ordinary complete key-family compiler.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetHostProofIndex_CompositeDependencyProjection_UsesTheOwnerCanonicalCoordinateOrder(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureComposite(model, reverse));
        var tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var source = Guid.Parse("22222222-2222-2222-2222-222222222222");

        // Act
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        var key = Assert.Single(
                Assert.Single(definition.HostReadProofs)
                    .Dependencies)
            .DomainKey;

        var projection = (Func<CompositeRule, ScopeKey>)key.Read!.Compile();
        var actual = projection(
            new CompositeRule
            {
                TenantId = tenant,
                SourceId = source,
            });

        // Assert
        Assert.Equal(new ScopeKey(tenant, source), actual);
        Assert.Equal(
            new[] { nameof(CompositeRule.TenantId), nameof(CompositeRule.SourceId) },
            key.Properties.Select(property => property.Name));

        Assert.Equal(
            new[] { nameof(ScopeKey.TenantId), nameof(ScopeKey.SourceId) },
            key.Components.Select(component => Assert.Single(component.Path)));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Indexes propagated generated domains and real table-sharing aliases without an entry scan.</summary>
    [Fact]
    public void GetHostProofIndex_SharedWriterAliases_KeepTheActualDomainSlotsAndGeneratedFkOutputs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model);
            model
                .Entity<CoverageScope>()
                .Property(row => row.Id)
                .ValueGeneratedOnAdd();

            model
                .Entity<CoverageNode>()
                .HasOne<CoverageScope>()
                .WithMany()
                .HasForeignKey(row => row.ScopeId);

            model
                .Entity<CoverageRuleAlias>()
                .ToTable("CoverageRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageRule>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<CoverageRuleAlias>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<CoverageRule>()
                .HasOne<CoverageRuleAlias>()
                .WithOne()
                .HasForeignKey<CoverageRuleAlias>(row => row.Id);
        });

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var dependency = context.Model.FindEntityType(typeof(CoverageRule))!;
        var alias = context.Model.FindEntityType(typeof(CoverageRuleAlias))!;
        var actual = index.Find(alias)!;
        var binding = Assert.Single(actual.DomainBindings);
        var domain = dependency.FindProperty(nameof(CoverageRule.ScopeId))!;

        // Assert
        Assert.Equal(domain.GetColumnName(), alias.FindProperty(nameof(CoverageRuleAlias.ScopeId))!.GetColumnName());
        Assert.Same(alias.FindProperty(nameof(CoverageRuleAlias.ScopeId)), binding.Properties[domain]);
        Assert.Contains(
            actual.GeneratedOutputs,
            property => property.Metadata.Name == nameof(CoverageRuleAlias.ScopeId)
                && property.OutputRoles.HasFlag(GraphHostProofAddressRole.Graph));

        Assert.Contains(
            index.Find(dependency)!.GeneratedOutputs,
            property => property.Metadata == domain && property.OutputRoles.HasFlag(GraphHostProofAddressRole.Graph));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureComposite(
        ModelBuilder model,
        bool reverse
    )
    {
        model
            .Entity<SourceScope>()
            .ToTable("CompositeCoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.TenantId,
                row.SourceId,
            });

        model
            .Entity<CompositeRule>()
            .ToTable("CompositeCoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        var normal = GraphKey.Components(
            (ScopeKey key) => new
            {
                key.TenantId,
                key.SourceId,
            },
            parts => new ScopeKey(parts.TenantId, parts.SourceId));

        model.HasGraph<CompositeCoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<SourceScope>(instance => instance
                .HasGraphKey(
                    normal,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CompositeRule>(node => node
                .HasGraphKey(
                    normal,
                    row => new
                    {
                        row.TenantId,
                        row.SourceId,
                    })
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<ScopeKey>(
                "composite-domains",
                proof =>
                {
                    proof
                        .FromInstance<SourceScope>()
                        .HostNodes<CompositeRule>();

                    if (reverse)
                    {
                        var shape = GraphKey.Components(
                            (ScopeKey key) => new
                            {
                                key.SourceId,
                                key.TenantId,
                            },
                            parts => new ScopeKey(parts.TenantId, parts.SourceId));

                        proof.DependencyComponents(
                            shape,
                            (CompositeRule row) => new
                            {
                                row.SourceId,
                                row.TenantId,
                            });
                    }
                    else
                    {
                        proof.DependencyComponents(
                            normal,
                            (CompositeRule row) => new
                            {
                                row.TenantId,
                                row.SourceId,
                            });
                    }
                });
        });
    }

    internal static void ConfigureShared(
        ModelBuilder model,
        bool named
    )
    {
        model
            .Entity<CoverageScope>()
            .ToTable("SharedCoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("SharedCoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesA")
            .ToTable("CoverageRulesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesB")
            .ToTable("CoverageRulesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesA")
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .SharedTypeEntity<CoverageRule>("CoverageRulesB")
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CoverageScope>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.HostNodes<CoverageNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id));

            graph.HasHostReadProof<long>(
                "named-dependency",
                proof => proof
                    .FromInstance<CoverageScope>()
                    .HostNodes<CoverageNode>()
                    .Dependency<CoverageRule>(
                        row => row.ScopeId,
                        named
                            ? "CoverageRulesA"
                            : null));
        });
    }

    internal static void Configure(
        ModelBuilder model,
        string mode = "host",
        bool adjacency = false
    )
    {
        var fixedGraph = mode is "fixed" or "fixed-literal" or "fixed-row-domain";
        model
            .Entity<CoverageScope>()
            .ToTable("CoverageScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .ToTable("CoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CoverageNode>()
            .HasAlternateKey(row => new
            {
                row.ScopeId,
                row.Id,
            });

        model
            .Entity<CoverageRule>()
            .ToTable("CoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<CoverageRule>()
            .HasOne<CoverageNode>()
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

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();

            if (fixedGraph)
            {
                graph.FixedInstance(7L);
            }
            else
            {
                graph.Instances<CoverageScope>(instance =>
                {
                    instance.HasGraphKey(row => row.Id);

                    if (mode is not ("private"
                        or "global"
                        or "disabled"
                        or "missing-version"
                        or "mixed-global-reverse"
                        or "private-split"
                        or "duplicate-private"))
                    {
                        instance.HasVersion(row => row.Revision);
                    }

                    if (mode is not ("mixed"
                        or "private"
                        or "global"
                        or "disabled"
                        or "missing-incarnation"
                        or "mixed-global"
                        or "private-split"
                        or "duplicate-private"))
                    {
                        instance.HasIncarnation(row => row.Incarnation);
                    }

                    if (mode is "mixed")
                    {
                        instance.PrivateProofs(proof => proof
                            .Incarnation()
                            .ToTable("CoverageInstanceTokens"));
                    }

                    if (mode is "private" or "duplicate-private")
                    {
                        instance.PrivateProofs(proof => proof
                            .Version()
                            .Incarnation()
                            .ToTable("CoverageInstanceTokens"));
                    }

                    if (mode is "private-split")
                    {
                        instance.PrivateProofs(proof => proof
                            .Version()
                            .ToTable("CoverageInstanceTokens"));
                    }
                });
            }

            graph.HostNodes<CoverageNode>(node =>
            {
                node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.Rules.Any(rule => rule.Enabled));

                if (!fixedGraph)
                {
                    node.HasGraphKey(row => row.ScopeId);
                }
            });

            if (mode is "global" || fixedGraph)
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CoverageGlobalTokens"));
            }

            if (mode is "mixed-global" or "private-split" or "duplicate-private")
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Incarnation()
                    .ToTable("CoverageGlobalTokens"));
            }

            if (mode is "mixed-global-reverse")
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .ToTable("CoverageGlobalTokens"));
            }

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("CoverageAdj"));
            }

            if (mode is not "disabled")
            {
                DeclareProof(graph, mode);
            }
        });
    }

    private static void DeclareProof(
        GraphModelBuilder<CoverageGraph> graph,
        string mode
    )
    {
        if (mode is "wrong-domain")
        {
            graph.HasHostReadProof<Guid>(
                "rule-admission",
                proof => proof
                    .FromInstance<CoverageScope>()
                    .HostNodes<CoverageNode>());

            return;
        }

        graph.HasHostReadProof<long>(
            "rule-admission",
            proof =>
            {
                if (mode is "global" or "fixed" or "fixed-literal" or "fixed-row-domain")
                {
                    proof.FromPrivateInstance();
                }
                else if (mode is not "no-owner")
                {
                    proof.FromInstance<CoverageScope>();
                }

                if (mode is "wrong-kind")
                {
                    proof.Nodes<CoverageNode>();
                }
                else
                {
                    proof.HostNodes<CoverageNode>();
                }

                if (mode is "fixed" or "missing-domain")
                {
                    proof.FixedDependency<CoverageRule>();
                }
                else if (mode is "fixed-literal")
                {
                    var shape = GraphKey.Components((long key) => new { Value = key }, parts => parts.Value);

                    proof.DependencyComponents(shape, (CoverageRule row) => new { Value = 7L });
                }
                else
                {
                    proof.Dependency<CoverageRule>(
                        rule => rule.ScopeId,
                        mode is "wrong-root"
                            ? "MissingRoot"
                            : null);
                }
            });
    }

    internal static void ConfigureFixedValue(
        ModelBuilder model
    )
    {
        model
            .Entity<CoverageNode>()
            .ToTable("FixedValueCoverageNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<CoverageRule>()
            .ToTable("FixedValueCoverageRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<FixedValueCoverageGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(new FamilyId(Guid.Parse("33333333-3333-3333-3333-333333333333")));

            graph.HostNodes<CoverageNode>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("FixedValueCoverageProofs"));

            graph.HasHostReadProof<FamilyId>(
                "fixed-value-domain",
                proof => proof
                    .FromPrivateInstance()
                    .HostNodes<CoverageNode>()
                    .FixedDependency<CoverageRule>());
        });
    }

    /// <summary>Proves existing byte-array fixed-key admission and actual mapped structural comparison.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Single_ExistingStructuralFixedKey_IsAdmittedByTheActualMappedEfAuthority(
        bool coverage
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            model => ConfigureStructuralFixed(model, coverage),
            conventions: conventions => conventions
                .Properties<byte[]>()
                .HaveMaxLength(16));

        var equivalent = (byte[])StructuralFixedKey.Clone();

        // Act
        var descriptor = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single();

        var property = context.Model.FindEntityType(
            GraphConstraintReconciler.ProofEntityName(
                descriptor.Identity,
                null))!.FindProperty("GraphAddress0")!;

        var comparer = property.GetKeyValueComparer();
        _ = context
            .Graph<StructuralFixedGraph>()
            .InGraph(StructuralFixedKey);

        // Assert
        Assert.Equal(typeof(byte[]), descriptor.GraphKeyType);
        Assert.Equal(16, property.GetMaxLength());
        Assert.Contains(
            property,
            ((IEntityType)property.DeclaringType)
            .GetKeys()
            .SelectMany(key => key.Properties));

        Assert.NotSame(StructuralFixedKey, equivalent);
        Assert.True(comparer.Equals(StructuralFixedKey, equivalent));
        Assert.NotSame(StructuralFixedKey, comparer.Snapshot(StructuralFixedKey));
        Assert.Equal(
            coverage
                ? 1
                : 0,
            descriptor.HostReadProofs.Count);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureStructuralFixed(
        ModelBuilder model,
        bool coverage
    )
    {
        model
            .Entity<CoverageNode>()
            .ToTable("StructuralFixedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageNode>()
            .Ignore(row => row.Rules);

        model
            .Entity<CoverageRule>()
            .ToTable("StructuralFixedRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CoverageRule>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model.HasGraph<StructuralFixedGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(StructuralFixedKey);

            graph.HostNodes<CoverageNode>(node => node.HasNodeKey(row => row.Id));
            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("StructuralFixedProofs"));

            if (coverage)
            {
                graph.HasHostReadProof<byte[]>(
                    "structural-fixed",
                    proof => proof
                        .FromPrivateInstance()
                        .HostNodes<CoverageNode>()
                        .FixedDependency<CoverageRule>());
            }
        });
    }

    /// <summary>
    /// Admits an equal structural domain and rejects changed bytes against the actual ordinary EF model.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_OrdinaryStructuralFixedDomainAdmission_RespectsTheExistingKeyAuthority(
        bool changed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            model => ConfigureStructuralFixed(model, true),
            conventions: conventions => conventions
                .Properties<byte[]>()
                .HaveMaxLength(16));

        var definition = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single();

        var proof = definition.HostReadProofs.Single();
        var dependency = proof.Dependencies.Single();
        var candidate = (byte[])StructuralFixedKey.Clone();

        if (changed)
        {
            candidate[0] ^= byte.MaxValue;
        }

        var key = new GraphKeyDescriptor(
            typeof(byte[]),
            [],
            Expression.Lambda(Expression.Constant(candidate), dependency.DomainKey.Read!.Parameters),
            null,
            null,
            canonicalPaths: dependency.DomainKey.CanonicalPaths,
            components:
            [
                new GraphKeyComponentDescriptor(
                    0,
                    [],
                    typeof(byte[]),
                    null,
                    new GraphConstantValue(typeof(byte[]), candidate),
                    dependency.DomainKey.Components[0].NativeValue),
            ]);

        var candidateDependency = new GraphHostReadDependencyDescriptor(
            dependency.Metadata,
            key,
            dependency.PhysicalLocator,
            dependency.WriteProperties);

        var candidateProof = new GraphHostReadProofDescriptor(
            proof.Name,
            proof.DomainKeyType,
            proof.OwnerPath,
            proof.PrivateOwner,
            proof.SourcePaths,
            [candidateDependency]);

        GraphModelDescriptor? admitted = null;

        // Act
        var failure = Record.Exception(() =>
        {
            // WHY: Runtime EF metadata omits design-only CHECK definitions. Reuse the
            // original captured document while testing the changed domain admission boundary.
            admitted = new GraphModelDescriptor(
                definition.AccessType,
                definition.Identity,
                definition.Rules,
                definition.GraphKeyType,
                definition.NodeKeyType,
                definition.EdgeKeyType,
                definition.FixedInstanceKey,
                definition.Sources,
                definition.PrivateInstanceProofs,
                definition.NativeFacts,
                definition.TimePolicy,
                definition.TimeConverter,
                definition.HasOpaqueTimeConverter,
                definition.IntegrityObligations,
                definition.Adjacency,
                [candidateProof],
                definition.StorageShape,
                definition.StorageChecks);
        });

        // Assert
        Assert.NotSame(definition.FixedInstanceKey?.UntypedValue, candidate);

        if (changed)
        {
            Assert.Null(admitted);
            Assert.Equal(
                GraphMappingFailureReason.InvalidManifest,
                Assert.IsType<GraphMappingException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(admitted);
            Assert.Equal(definition.StorageShape, admitted.StorageShape);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reuses source/owner projections for real old/current entry views, including a fixed graph.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_CoveredSourceAndOwnerWrites_KeepTheirActualDomainProjection(
        bool fixedGraph
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureSourceBindings(model, fixedGraph));
        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        var scope = fixedGraph
            ? null
            : new CoverageScope
            {
                Id = 7,
                Revision = 1,
                Incarnation = Guid.NewGuid(),
            };

        if (scope is not null)
        {
            context.Attach(scope);
        }

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var proof = definition.HostReadProofs.Single();
        var source = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var binding = index.Find(entry.EntityType)!.DomainBindings.Single();

        // Act
        node.ScopeId = 11;
        node.Enabled = false;

        if (scope is not null)
        {
            scope.Revision++;
        }

        adapter.DetectChanges();

        // Assert
        Assert.Empty(proof.Dependencies);
        Assert.Same(source, binding.Source);
        Assert.Same(source.Metadata, binding.Dependency.Metadata);
        Assert.Equal(17L, entry.GetCurrentValue(binding.Properties[binding.Dependency.PhysicalLocator[0].Metadata]));

        if (fixedGraph)
        {
            Assert.Empty(binding.Dependency.DomainKey.Properties);
            Assert.Equal(
                7L,
                Assert.Single(binding.Dependency.DomainKey.Components)
                    .Literal!.Value);

            var privateEntity = context.Model.FindEntityType(
                GraphConstraintReconciler.ProofEntityName(
                    definition.Identity,
                    null))!;

            Assert.Empty(index.Find(privateEntity)!.DomainBindings);
        }
        else
        {
            Assert.Same(source.GraphKey, binding.Dependency.DomainKey);
            var key = binding.Properties[binding.Dependency.DomainKey.Properties.Single()
                .Metadata];

            var ownerEntry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(CoverageScope));
            var ownerBinding = index.Find(ownerEntry.EntityType)!.DomainBindings.Single();
            var ownerKey = ownerBinding.Properties[ownerBinding.Dependency.DomainKey.Properties.Single()
                .Metadata];

            Assert.Equal(7L, entry.GetOriginalValue(key));
            Assert.Equal(11L, entry.GetCurrentValue(key));
            Assert.Same(proof.OwnerSource, ownerBinding.Source);
            Assert.Same(proof.OwnerSource!.GraphKey, ownerBinding.Dependency.DomainKey);
            Assert.Equal(7L, ownerEntry.GetOriginalValue(ownerKey));
            Assert.Equal(7L, ownerEntry.GetCurrentValue(ownerKey));
            Assert.True(
                ownerEntry.IsModified(
                    proof.HostVersion!.Properties.Single()
                        .Metadata));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Shares source/owner aliases while excluding unrelated payload from selected snapshots.</summary>
    [Fact]
    public void GetHostProofIndex_CoveredSourceAndOwnerAliases_ReuseActualSlotsWithoutBroadeningPayloadSnapshots()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureSourceBindings(model, aliases: true));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var node = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var owner = definition.HostReadProofs.Single()
            .OwnerSource!;

        var nodeAlias = context.Model.FindEntityType(typeof(BoundSourceNodeAlias))!;
        var ownerAlias = context.Model.FindEntityType(typeof(BoundScopeAlias))!;
        var nodeSelection = index.Find(nodeAlias)!;
        var nodeBinding = nodeSelection.DomainBindings.Single();
        var ownerBinding = index.Find(ownerAlias)!.DomainBindings.Single();

        // Assert
        Assert.Same(node, nodeBinding.Source);
        Assert.Same(owner, ownerBinding.Source);
        Assert.Same(
            nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.ScopeId)),
            nodeBinding.Properties[node.GraphKey!.Properties.Single()
                .Metadata]);

        Assert.Same(
            ownerAlias.FindProperty(nameof(BoundScopeAlias.Id)),
            ownerBinding.Properties[owner.GraphKey!.Properties.Single()
                .Metadata]);

        Assert.Contains(
            nodeSelection.Properties,
            property => property.Metadata == nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.Enabled)));

        Assert.DoesNotContain(
            nodeSelection.Properties,
            property => property.Metadata == nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.Payload)));

        Assert.Contains(
            nodeBinding.Dependency.WriteProperties,
            property => property.Name == nameof(BoundSourceNode.Payload));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureSourceBindings(
        ModelBuilder model,
        bool fixedGraph = false,
        bool aliases = false,
        bool sourcePredicate = true
    )
    {
        model
            .Entity<BoundSourceNode>()
            .ToTable("BoundSourceNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Payload)
            .HasMaxLength(256);

        if (!fixedGraph)
        {
            model
                .Entity<CoverageScope>()
                .ToTable("BoundSourceScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageScope>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<BoundSourceNode>()
                .HasOne<CoverageScope>()
                .WithMany()
                .HasForeignKey(row => row.ScopeId);
        }

        if (aliases)
        {
            model
                .Entity<BoundSourceNodeAlias>()
                .ToTable("BoundSourceNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BoundSourceNodeAlias>()
                .Property(row => row.Payload)
                .HasMaxLength(256);

            model
                .Entity<BoundSourceNode>()
                .HasOne<BoundSourceNodeAlias>()
                .WithOne()
                .HasForeignKey<BoundSourceNodeAlias>(row => row.StorageId);

            model
                .Entity<BoundSourceNode>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<BoundSourceNodeAlias>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<BoundSourceNode>()
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            model
                .Entity<BoundSourceNodeAlias>()
                .Property(row => row.Enabled)
                .HasColumnName("Enabled");

            model
                .Entity<BoundSourceNode>()
                .Property(row => row.Payload)
                .HasColumnName("Payload");

            model
                .Entity<BoundSourceNodeAlias>()
                .Property(row => row.Payload)
                .HasColumnName("Payload");

            model
                .Entity<BoundScopeAlias>()
                .ToTable("BoundSourceScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageScope>()
                .HasOne<BoundScopeAlias>()
                .WithOne()
                .HasForeignKey<BoundScopeAlias>(row => row.Id);

            model
                .Entity<CoverageScope>()
                .Property(row => row.Revision)
                .HasColumnName("Revision");

            model
                .Entity<BoundScopeAlias>()
                .Property(row => row.Revision)
                .HasColumnName("Revision");

            model
                .Entity<CoverageScope>()
                .Property(row => row.Incarnation)
                .HasColumnName("Incarnation");

            model
                .Entity<BoundScopeAlias>()
                .Property(row => row.Incarnation)
                .HasColumnName("Incarnation");
        }

        model.HasGraph<CoverageGraph>(graph =>
        {
            graph.IsDirected();

            if (fixedGraph)
            {
                graph
                    .FixedInstance(7L)
                    .PrivateInstanceProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("BoundSourceFixedProofs"));
            }
            else
            {
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));
            }

            graph.HostNodes<BoundSourceNode>(node =>
            {
                node.HasNodeKey(row => row.Id);

                if (sourcePredicate)
                {
                    node.WhereSource(row => row.Enabled);
                }

                if (!fixedGraph)
                {
                    node.HasGraphKey(row => row.ScopeId);
                }
            });

            graph.HasHostReadProof<long>(
                "source-routes",
                proof =>
                {
                    if (fixedGraph)
                    {
                        proof.FromPrivateInstance();
                    }
                    else
                    {
                        proof.FromInstance<CoverageScope>();
                    }

                    proof.HostNodes<BoundSourceNode>();
                });
        });
    }

    /// <summary>Protects an actual global-filter input even without a Graph source predicate.</summary>
    [Fact]
    public void DetectChanges_Global_FilterRowInputIsARelevantSelectedWriteWithoutWhereSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureSourceBindings(model, sourcePredicate: false);
            model
                .Entity<BoundSourceNode>()
                .HasQueryFilter(row => row.Enabled);
        });

        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var source = index
            .Definitions
            .Single()
            .Sources
            .Single(item => item.Kind is GraphSourceKind.HostNode);

        var selection = index.Find(entry.EntityType)!;

        // Act
        node.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        Assert.True(relevant);
        Assert.DoesNotContain(source.Roles, role => role.Kind is GraphRoleKind.SourceFilter);
        Assert.NotEmpty(entry.EntityType.GetDeclaredQueryFilters());
        Assert.Contains(
            selection.Properties,
            property => property.Metadata == entry.EntityType.FindProperty(nameof(BoundSourceNode.Enabled)));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Separates independent owner components while retaining the global admission union.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_BindingWriteFootprints_KeepIndependentOwnerComponentsSeparate(
        bool aliases
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureIndependentOwners(model, aliases));
        var owner = new IndependentOwner
        {
            Id = 7,
            V1 = 1,
            V2 = 2,
            I1 = Guid.NewGuid(),
            I2 = Guid.NewGuid(),
        };

        context.Attach(owner);
        var alias = aliases
            ? new IndependentOwnerAlias
            {
                Id = owner.Id,
                FirstRevision = owner.V1,
                SecondRevision = owner.V2,
                FirstIncarnation = owner.I1,
                SecondIncarnation = owner.I2,
            }
            : null;

        if (alias is not null)
        {
            context.Attach(alias);
        }

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType
            == (aliases
                ? typeof(IndependentOwnerAlias)
                : typeof(IndependentOwner)));

        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        var first = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(FirstOwnerGraph));

        var second = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(SecondOwnerGraph));

        // Act
        if (alias is not null)
        {
            alias.FirstRevision++;
        }
        else
        {
            owner.V1++;
        }

        adapter.DetectChanges();
        var globallyRelevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        var v1 = entry.EntityType.FindProperty(
            aliases
                ? nameof(IndependentOwnerAlias.FirstRevision)
                : nameof(IndependentOwner.V1))!;

        var v2 = entry.EntityType.FindProperty(
            aliases
                ? nameof(IndependentOwnerAlias.SecondRevision)
                : nameof(IndependentOwner.V2))!;

        Assert.True(globallyRelevant);
        Assert.Contains(selection.Properties, property => property.Metadata == v1);
        Assert.Contains(selection.Properties, property => property.Metadata == v2);
        Assert.Contains(v1, first.SelectedWriteProperties);
        Assert.DoesNotContain(v2, first.SelectedWriteProperties);
        Assert.Contains(v2, second.SelectedWriteProperties);
        Assert.DoesNotContain(v1, second.SelectedWriteProperties);
        Assert.Contains(first.SelectedWriteProperties, entry.IsModified);
        Assert.DoesNotContain(second.SelectedWriteProperties, entry.IsModified);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains a source's consumed keys and predicate without selecting unrelated payload.</summary>
    [Fact]
    public void Single_SourceWriteFootprint_PreservesSelectedPredicateKeysAndExcludesUnconsumedPayload()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureSourceBindings(model));

        // Act
        var source = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single()
            .Sources
            .Single(item => item.Kind is GraphSourceKind.HostNode);

        var binding = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(source.Metadata)!.DomainBindings.Single();

        // Assert
        foreach (var name in new[]
            {
                nameof(BoundSourceNode.StorageId),
                nameof(BoundSourceNode.ScopeId),
                nameof(BoundSourceNode.Id),
                nameof(BoundSourceNode.Enabled),
            })
        {
            Assert.Contains(source.Metadata.FindProperty(name)!, binding.SelectedWriteProperties);
        }

        Assert.DoesNotContain(
            source.Metadata.FindProperty(nameof(BoundSourceNode.Payload))!,
            binding.SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Keeps explicit dependencies conservative even when an input is absent from graph roles.</summary>
    [Fact]
    public void GetHostProofIndex_ExplicitDependencyWriteFootprint_RemainsCompleteForUnconsumedMappedInputs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var dependency = index
            .Definitions
            .Single()
            .HostReadProofs
            .Single()
            .Dependencies
            .Single();

        var binding = index.Find(dependency.Metadata)!.DomainBindings.Single();

        // Assert
        Assert.Null(binding.Source);
        Assert.Equal(
            dependency
                .Metadata
                .GetProperties()
                .OrderBy(property => property.Name, StringComparer.Ordinal),
            binding.SelectedWriteProperties.OrderBy(property => property.Name, StringComparer.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureIndependentOwners(
        ModelBuilder model,
        bool aliases
    )
    {
        model
            .Entity<IndependentOwner>()
            .ToTable("IndependentOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<IndependentOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .ToTable("IndependentNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BoundSourceNode>()
            .Property(row => row.Payload)
            .HasMaxLength(256);

        if (aliases)
        {
            model
                .Entity<IndependentOwnerAlias>()
                .ToTable("IndependentOwners")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<IndependentOwner>()
                .HasOne<IndependentOwnerAlias>()
                .WithOne()
                .HasForeignKey<IndependentOwnerAlias>(row => row.Id);

            model
                .Entity<IndependentOwner>()
                .Property(row => row.V1)
                .HasColumnName("V1");

            model
                .Entity<IndependentOwnerAlias>()
                .Property(row => row.FirstRevision)
                .HasColumnName("V1");

            model
                .Entity<IndependentOwner>()
                .Property(row => row.V2)
                .HasColumnName("V2");

            model
                .Entity<IndependentOwnerAlias>()
                .Property(row => row.SecondRevision)
                .HasColumnName("V2");

            model
                .Entity<IndependentOwner>()
                .Property(row => row.I1)
                .HasColumnName("I1");

            model
                .Entity<IndependentOwnerAlias>()
                .Property(row => row.FirstIncarnation)
                .HasColumnName("I1");

            model
                .Entity<IndependentOwner>()
                .Property(row => row.I2)
                .HasColumnName("I2");

            model
                .Entity<IndependentOwnerAlias>()
                .Property(row => row.SecondIncarnation)
                .HasColumnName("I2");
        }

        model.HasGraph<FirstOwnerGraph>(graph => ConfigureGraph(graph, row => row.V1, row => row.I1));
        model.HasGraph<SecondOwnerGraph>(graph => ConfigureGraph(graph, row => row.V2, row => row.I2));

        static void ConfigureGraph<TGraph>(
            GraphModelBuilder<TGraph> graph,
            Expression<Func<IndependentOwner, long>> version,
            Expression<Func<IndependentOwner, Guid>> incarnation
        )
            where TGraph : GraphAccess
        {
            graph.IsDirected();
            graph.Instances<IndependentOwner>(instance => instance
                .HasGraphKey(row => row.Id)
                .HasVersion(version)
                .HasIncarnation(incarnation));

            graph.HostNodes<BoundSourceNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.HasHostReadProof<long>(
                "independent",
                proof => proof
                    .FromInstance<IndependentOwner>()
                    .HostNodes<BoundSourceNode>());
        }
    }

    /// <summary>Projects global-filter participation to the actual shared writer slot.</summary>
    [Fact]
    public void DetectChanges_Global_FilterSharedAliasWriteUsesTheActualSelectedSlot()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureSourceBindings(model, aliases: true, sourcePredicate: false);
            model
                .Entity<BoundSourceNode>()
                .HasQueryFilter(row => row.Enabled);
        });

        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        var alias = new BoundSourceNodeAlias
        {
            StorageId = 17,
            ScopeId = 7,
            Enabled = true,
        };

        context.Attach(node);
        context.Attach(alias);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNodeAlias));
        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        // Act
        alias.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        var enabled = entry.EntityType.FindProperty(nameof(BoundSourceNodeAlias.Enabled))!;

        Assert.True(relevant);
        Assert.Contains(
            enabled,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.DoesNotContain(
            entry.EntityType.FindProperty(nameof(BoundSourceNodeAlias.Payload))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reads every named filter and its explicit actual shadow-property input.</summary>
    [Fact]
    public void Property_NamedGlobalShadow_FilterInputsRemainSelectedWithoutPayloadExpansion()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureSourceBindings(model, sourcePredicate: false);
            model
                .Entity<BoundSourceNode>()
                .Property<bool>("Visible");

            model
                .Entity<BoundSourceNode>()
                .HasQueryFilter("Enabled", row => row.Enabled)
                .HasQueryFilter("Visibility", row => EF.Property<bool>(row, "Visible"));
        });

        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        context
            .Entry(node)
            .Property<bool>("Visible")
            .CurrentValue = true;

        context.Entry(node)
            .State = EntityState.Unchanged;

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNode));
        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        // Act
        context
            .Entry(node)
            .Property<bool>("Visible")
            .CurrentValue = false;

        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        Assert.True(relevant);
        Assert.Equal(
            2,
            entry.EntityType.GetDeclaredQueryFilters()
                .Count);

        Assert.Contains(
            entry.EntityType.FindProperty("Visible")!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Contains(
            entry.EntityType.FindProperty(nameof(BoundSourceNode.Enabled))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.DoesNotContain(
            entry.EntityType.FindProperty(nameof(BoundSourceNode.Payload))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Includes a consumed source's filter declared only on its actual EF base type.</summary>
    [Fact]
    public void DetectChanges_InheritedGlobal_FilterInputIsSelectedForTheActualDerivedSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FilterBase>()
                .ToTable("InheritedFilterNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<FilterBase>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FilterBase>()
                .HasQueryFilter(row => row.Enabled);

            model
                .Entity<InheritedFilterNode>()
                .HasBaseType<FilterBase>();

            model
                .Entity<CoverageScope>()
                .ToTable("InheritedFilterScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model.HasGraph<InheritedFilterGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));

                graph.HostNodes<InheritedFilterNode>(source => source
                    .HasGraphKey(row => row.ScopeId)
                    .HasNodeKey(row => row.Id));

                graph.HasHostReadProof<long>(
                    "inherited",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .HostNodes<InheritedFilterNode>());
            });
        });

        var node = new InheritedFilterNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(InheritedFilterNode));
        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        // Act
        node.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        Assert.True(relevant);
        Assert.Empty(entry.EntityType.GetDeclaredQueryFilters());
        Assert.NotEmpty(entry.EntityType.BaseType!.GetDeclaredQueryFilters());
        Assert.Contains(
            entry.EntityType.FindProperty(nameof(FilterBase.Enabled))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Keeps actual relationship and foreign facts without inferring writer authority.</summary>
    [Fact]
    public void DetectChanges_IndirectGlobal_FilterInputsUseActualRelationshipsAndDeclaredForeignCoverage()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<NavigationFilterNode>()
                .ToTable("NavigationFilterNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<NavigationFilterNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<NavigationFilterNode>()
                .HasOne(row => row.Rule)
                .WithMany()
                .HasForeignKey(row => row.RuleId);

            model
                .Entity<NavigationFilterNode>()
                .HasQueryFilter(row => row.Rule.Enabled);

            model
                .Entity<NavigationFilterRule>()
                .ToTable("NavigationFilterRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<NavigationFilterRule>()
                .Property(row => row.Payload)
                .HasMaxLength(256);

            model
                .Entity<CoverageScope>()
                .ToTable("NavigationFilterScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model.HasGraph<NavigationFilterGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));

                graph.HostNodes<NavigationFilterNode>(source => source
                    .HasGraphKey(row => row.ScopeId)
                    .HasNodeKey(row => row.Id));

                graph.HasHostReadProof<long>(
                    "navigation",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .HostNodes<NavigationFilterNode>()
                        .Dependency<NavigationFilterRule>(row => row.ScopeId));
            });
        });

        var node = new NavigationFilterNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            RuleId = 4,
            Rule = new NavigationFilterRule
            {
                Id = 4,
                ScopeId = 7,
                Enabled = true,
            },
        };

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(NavigationFilterNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var source = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var rule = context.Model.FindEntityType(typeof(NavigationFilterRule))!;
        var selection = index.Find(entry.EntityType)!;

        // Act
        node.RuleId = 5;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);
        var inputs = GraphModelFactSelection.SelectedProperties(source);

        // Assert
        Assert.True(relevant);
        Assert.Contains(entry.EntityType.FindProperty(nameof(NavigationFilterNode.RuleId))!, inputs);
        Assert.Contains(rule.FindProperty(nameof(NavigationFilterRule.Id))!, inputs);
        Assert.Contains(rule.FindProperty(nameof(NavigationFilterRule.Enabled))!, inputs);
        Assert.Contains(
            entry.EntityType.FindProperty(nameof(NavigationFilterNode.RuleId))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Null(
            index.Find(rule)!.DomainBindings.Single()
                .Source);

        Assert.Contains(
            rule.FindProperty(nameof(NavigationFilterRule.Payload))!,
            index.Find(rule)!.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains a server default independently of Data provenance and optional read-proof coverage.</summary>
    [Theory]
    [InlineData("literal", false, true, true)]
    [InlineData("literal", true, true, true)]
    [InlineData("sql", false, true, true)]
    [InlineData("sql", true, true, true)]
    [InlineData("required", false, false, false)]
    [InlineData("required", true, false, false)]
    [InlineData("nullable", false, false, true)]
    [InlineData("nullable", true, false, true)]
    public void Get_NativeCreationData_KeepsIndependentDefaultAndOmissionFacts(
        string mode,
        bool proofs,
        bool serverDefault,
        bool canOmit
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureCreation(model, mode, proofs));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(CreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(CreationNode));
        var property = source.CreationProperties.Single(item => item.Property.Name == nameof(CreationNode.Text));
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.Equal(GraphCreationValueSource.Data, property.ValueSource);
        Assert.Equal(serverDefault, property.NativeCreation.HasServerDefault);
        Assert.False(property.NativeCreation.IsComputed);
        Assert.False(property.NativeCreation.IsServerIdentity);
        Assert.Equal(PropertySaveBehavior.Save, property.NativeCreation.BeforeSaveBehavior);
        Assert.Equal(canOmit, property.CanOmitForNativeInsert);
        Assert.True(property.CanAssignForNativeInsert);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(proofs, descriptor.HostReadProofs.Count > 0);
        Assert.Equal(
            serverDefault || proofs
                ? GraphManifest.StorageFormat
                : null,
            descriptor.StorageShape?.Format);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Distinguishes server identity, client generation and insertion suppression.</summary>
    [Theory]
    [InlineData("identity", "StorageId", false, true, true, true)]
    [InlineData("client-guid", "ClientId", false, false, false, true)]
    [InlineData("hilo", "StorageId", false, false, false, true)]
    [InlineData("custom-on-add", "Auxiliary", false, false, false, true)]
    [InlineData("computed", "Auxiliary", true, false, true, false)]
    [InlineData("ignored", "Auxiliary", false, false, false, false)]
    public void Get_NativeCreationGeneration_UsesActualProducerAndInsertionBehavior(
        string mode,
        string name,
        bool computed,
        bool identity,
        bool canOmit,
        bool canAssign
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureCreation(model, mode));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(CreationGraph));
        var source = descriptor.Sources.Single(item => item.Metadata.ClrType == typeof(CreationNode));
        var property = source.CreationProperties.Single(item => item.Property.Name == name);
        var manifest = (string)context.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.False(property.NativeCreation.HasServerDefault);
        Assert.Equal(computed, property.NativeCreation.IsComputed);
        Assert.Equal(identity, property.NativeCreation.IsServerIdentity);
        Assert.Equal(canOmit, property.CanOmitForNativeInsert);
        Assert.Equal(canAssign, property.CanAssignForNativeInsert);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(GraphManifest.StorageFormat, descriptor.StorageShape!.Format);
        Assert.Empty(descriptor.HostReadProofs);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves explicit producer and insertion permissions when source metadata is rebound.</summary>
    [Theory]
    [InlineData("nullable", "Text", true, true)]
    [InlineData("required", "Text", false, true)]
    [InlineData("identity", "StorageId", true, true)]
    [InlineData("client-guid", "ClientId", false, true)]
    [InlineData("ignored", "Auxiliary", false, false)]
    [InlineData("literal", "Text", true, true)]
    [InlineData("computed", "Auxiliary", true, false)]
    public void Single_ReboundCreationFacts_PreserveExplicitNativePermissions(
        string mode,
        string name,
        bool canOmit,
        bool canAssign
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureCreation(model, mode));
        var source = GraphModelMapping
            .Get(context.Model, typeof(CreationGraph))
            .Sources
            .Single(item => item.Metadata.ClrType == typeof(CreationNode));

        var captured = source.CreationProperties.Single(item => item.Property.Name == name);

        // Act
        var rebound = source
            .Rebind(context.Model)
            .CreationProperties
            .Single(item => item.Property.Name == name);

        // Assert
        Assert.Same(captured.NativeCreation, rebound.NativeCreation);
        Assert.Equal(canOmit, rebound.CanOmitForNativeInsert);
        Assert.Equal(canAssign, rebound.CanAssignForNativeInsert);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static void ConfigureCreation(
        ModelBuilder model,
        string mode,
        bool proofs = false,
        bool mixed = false
    )
    {
        model
            .Entity<CreationScope>()
            .ToTable("CreationScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CreationScope>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .ToTable("CreationNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<CreationNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.ClientId)
            .ValueGeneratedNever();

        model
            .Entity<CreationNode>()
            .Property(row => row.Text)
            .HasMaxLength(64);

        switch (mode)
        {
            case "literal":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired()
                    .HasDefaultValue("server-text");

                break;
            case "sql":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired()
                    .HasDefaultValueSql("'server-text'");

                break;
            case "required":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Text)
                    .IsRequired();

                break;
            case "identity":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.StorageId)
                    .HasMySqlValueGenerationStrategy(MySqlValueGenerationStrategy.AutoIncrement);

                break;
            case "client-guid":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.ClientId)
                    .ValueGeneratedOnAdd();

                break;
            case "hilo":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.StorageId)
                    .UseHiLo("CreationSequence");

                break;
            case "custom-on-add":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .ValueGeneratedOnAdd();

                break;
            case "computed":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .HasComputedColumnSql("1");

                break;
            case "ignored":
                model
                    .Entity<CreationNode>()
                    .Property(row => row.Auxiliary)
                    .Metadata
                    .SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);

                break;
            case "tph":
                model
                    .Entity<CreationNode>()
                    .HasDiscriminator<string>("NodeKind")
                    .HasValue<CreationNode>("base")
                    .HasValue<DerivedCreationNode>("leaf");

                break;
        }

        if (mode is "tph")
        {
            Define<DerivedCreationNode>();
        }
        else
        {
            Define<CreationNode>();
        }

        if (mixed)
        {
            model
                .Entity<OtherCreationNode>()
                .ToTable("OtherCreationNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<OtherCreationNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<OtherCreationGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CreationScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.HostNodes<OtherCreationNode>(node => node
                    .HasGraphKey(row => row.ScopeId)
                    .HasNodeKey(row => row.Id));
            });
        }

        void Define<TNode>()
            where TNode : CreationNode => model.HasGraph<CreationGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CreationScope>(instance =>
            {
                instance.HasGraphKey(row => row.Id);

                if (proofs)
                {
                    // WHY: No-proof parity must exercise an actually unselected model-wide proof index.
                    instance
                        .HasVersion(row => row.Revision)
                        .HasIncarnation(row => row.Incarnation);
                }
            });

            graph.HostNodes<TNode>(node => node
                .HasGraphKey(row => row.ScopeId)
                .HasNodeKey(row => row.Id)
                .HasData(new GraphData<string?>("text"), data => data.Value(row => row.Text)));

            if (proofs)
            {
                graph.HasHostReadProof<long>(
                    "creation-coverage",
                    proof => proof
                        .FromInstance<CreationScope>()
                        .HostNodes<TNode>());
            }
        });
    }

    /// <summary>Keeps physical fact equality stable across separately materialized selected codecs.</summary>
    [Fact]
    public void Equals_SelectedConverterInstances_DoNotChangePhysicalNativeColumnFactEquality()
    {
        // Arrange
        var first = new GraphNativePropertyFacts(
            "Owner",
            "Kind",
            "Owners",
            null,
            "Kind",
            "tinyint unsigned",
            null,
            typeof(byte),
            false,
            null,
            null,
            null,
            null)
        {
            SelectedValueConverter = new EnumToNumberConverter<EdgeKind, byte>(),
        };

        var second = first with { SelectedValueConverter = new EnumToNumberConverter<EdgeKind, byte>() };

        // Act
        var same = first.Equals(second);
        var equalHash = first.GetHashCode() == second.GetHashCode();
        var distinct = new[] { first, second }
            .Distinct()
            .ToArray();

        // Assert
        Assert.NotSame(first.SelectedValueConverter, second.SelectedValueConverter);
        Assert.True(same);
        Assert.True(equalHash);
        Assert.Single(distinct);
    }

    /// <summary>Names the graph independently of its host entity types.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageGraph : GraphAccess<long, long>;

    /// <summary>Names a graph with a complete composite domain.</summary>
    public sealed class CompositeCoverageGraph : GraphAccess<ScopeKey, long>;

    /// <summary>Uses the existing fixed mapped-value authority for every dependency write.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedValueCoverageGraph : GraphAccess<FamilyId, long>;

    /// <summary>Supplies one mapped writer projection for a composite domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeRule
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public Guid TenantId { get; set; }

        /// <summary>Gets or sets the source coordinate.</summary>
        public Guid SourceId { get; set; }
    }

    /// <summary>Owns the existing host instance proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageScope
    {
        /// <summary>Gets or sets the canonical domain identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host revision component.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the host lifetime component.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Supplies host participation governed by a relational dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageNode
    {
        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical graph scope.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the rules used by the existing source predicate.</summary>
        public List<CoverageRule> Rules { get; set; } = [];
    }

    /// <summary>Represents an explicitly declared relational writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageRule
    {
        /// <summary>Gets or sets the physical writer locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the single domain projection read before and after a write.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the scoped node foreign-key component.</summary>
        public long NodeId { get; set; }

        /// <summary>Gets or sets the actual admission condition.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets a conservatively covered host payload.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>Writes the same real dependency row through a distinct EF table-sharing entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CoverageRuleAlias
    {
        /// <summary>Gets or sets the shared physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the shared graph-domain column.</summary>
        public long ScopeId { get; set; }
    }

    /// <summary>Maps a single physical writer to two complete canonical instance domains.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MultiDomainRule
    {
        /// <summary>Gets or sets the physical writer locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first complete graph domain.</summary>
        public long SourceScopeId { get; set; }

        /// <summary>Gets or sets the second complete graph domain.</summary>
        public long TargetScopeId { get; set; }
    }

    /// <summary>Uses an already admitted mapped binary canonical fixed-key scalar.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StructuralFixedGraph : GraphAccess<byte[], long>;

    /// <summary>Supplies a covered mutable source with an independent physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundSourceNode
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the selected source predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an unconsumed host payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Writes shared source columns through a distinct actual EF entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundSourceNodeAlias
    {
        /// <summary>Gets or sets the shared physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the shared graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the shared selected predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the shared unconsumed payload.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Writes existing owner proof components through a shared actual EF entry.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BoundScopeAlias
    {
        /// <summary>Gets or sets the shared instance key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the shared Host version component.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the shared Host incarnation component.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Stores independent existing proof components on one physical owner row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentOwner
    {
        /// <summary>Gets or sets the common graph domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first graph's version.</summary>
        public long V1 { get; set; }

        /// <summary>Gets or sets the second graph's version.</summary>
        public long V2 { get; set; }

        /// <summary>Gets or sets the first graph's incarnation.</summary>
        public Guid I1 { get; set; }

        /// <summary>Gets or sets the second graph's incarnation.</summary>
        public Guid I2 { get; set; }
    }

    /// <summary>Maps independent proof columns through differently named actual alias slots.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class IndependentOwnerAlias
    {
        /// <summary>Gets or sets the shared domain.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first shared version.</summary>
        public long FirstRevision { get; set; }

        /// <summary>Gets or sets the second shared version.</summary>
        public long SecondRevision { get; set; }

        /// <summary>Gets or sets the first shared incarnation.</summary>
        public Guid FirstIncarnation { get; set; }

        /// <summary>Gets or sets the second shared incarnation.</summary>
        public Guid SecondIncarnation { get; set; }
    }

    /// <summary>Selects the first existing independent owner components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FirstOwnerGraph : GraphAccess<long, long>;

    /// <summary>Selects the second existing independent owner components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SecondOwnerGraph : GraphAccess<long, long>;

    /// <summary>Declares a global filter only on the actual EF inheritance root.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public abstract class FilterBase
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the inherited participation input.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies the actual derived host population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InheritedFilterNode : FilterBase
    {
        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Selects a source participating through an inherited EF filter.</summary>
    public sealed class InheritedFilterGraph : GraphAccess<long, long>;

    /// <summary>Reads participation through an actual mapped reference navigation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NavigationFilterNode
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the actual relationship coordinate.</summary>
        public long RuleId { get; set; }

        /// <summary>Gets or sets the mapped participation rule.</summary>
        public required NavigationFilterRule Rule { get; set; }
    }

    /// <summary>Declares complete coverage for the foreign participation writer.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NavigationFilterRule
    {
        /// <summary>Gets or sets the physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the declared affected graph domain.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the foreign participation input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets an input covered conservatively by the explicit dependency.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Selects a source with an explicitly covered foreign filter dependency.</summary>
    public sealed class NavigationFilterGraph : GraphAccess<long, long>;

    /// <summary>Provides the native creation metadata under test.</summary>
    public sealed class CreationGraph : GraphAccess<long, long>;

    /// <summary>Provides an independently trivial definition in a mixed generated model.</summary>
    public sealed class OtherCreationGraph : GraphAccess<long, long>;

    /// <summary>Owns the declared graph and optional Host proof components.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CreationScope
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host version.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the Host lifetime identity.</summary>
        public Guid Incarnation { get; set; }
    }

    /// <summary>Supplies distinct actual insertion destinations without invoking a Host constructor.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class CreationNode
    {
        /// <summary>Gets or sets the actual physical primary key.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long ScopeId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the independently configured client-generated destination.</summary>
        public Guid ClientId { get; set; }

        /// <summary>Gets or sets a computed, ignored or client-only generated destination.</summary>
        public long Auxiliary { get; set; }

        /// <summary>Gets or sets the explicit Data destination.</summary>
        public string? Text { get; set; }
    }

    /// <summary>Provides an actual selected TPH leaf for discriminator retention.</summary>
    public sealed class DerivedCreationNode : CreationNode;

    /// <summary>Provides a separate trivial source without native generation or defaults.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OtherCreationNode
    {
        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the graph identity.</summary>
        public long ScopeId { get; set; }
    }
}
