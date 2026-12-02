namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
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
}
