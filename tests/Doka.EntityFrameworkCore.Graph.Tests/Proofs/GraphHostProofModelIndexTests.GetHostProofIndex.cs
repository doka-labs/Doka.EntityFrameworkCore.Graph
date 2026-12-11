namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public void GetHostProofIndex_AdjacencyWithoutOptionalProofs_SelectsTheActualHostWriterFootprint()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("HostAdj")));
        });

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);

        // Assert
        Assert.False(index.IsEmpty);
        Assert.Equal(
            typeof(BasicGraph),
            Assert.Single(index.Definitions)
                .AccessType);

        Assert.NotNull(index.Find(context.Model.FindEntityType(typeof(BasicEdge))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("host")]
    [InlineData("private")]
    public void GetHostProofIndex_OrdinaryIndex_DiscoversOnlyActualSelectedDefinitionsBeforeAnyTypedGraph(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));
        var actualModel = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(actualModel);
        var again = GraphModelMapping.GetHostProofIndex(actualModel);

        // Assert
        Assert.Same(index, again);
        Assert.Equal(mode is "none", index.IsEmpty);
        Assert.Equal(
            mode is "none"
                ? 0
                : 1,
            index.Definitions.Count);

        Assert.DoesNotContain(index.Definitions, definition => definition.AccessType == typeof(UnselectedGraph));

        if (mode is not "none")
        {
            var definition = Assert.Single(index.Definitions);
            Assert.Equal(typeof(SelectedGraph), definition.AccessType);
            Assert.Equal(mode is "private", definition.PrivateInstanceProofs is not null);
            Assert.Contains(index.Entities, entity => entity.Metadata.ClrType == typeof(ProofNode));
            Assert.All(index.Entities, entity => Assert.Same(actualModel, entity.Metadata.Model));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NoGraphModelAndUnselectedGraphModel_ShareTheEmptyForwardingIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var plain = fixture.Create(model => model
            .Entity<UnrelatedEntity>()
            .HasKey(row => row.Id));

        using var unselected = fixture.Create(model => Configure(model, "none"));

        // Act
        var first = GraphModelMapping.GetHostProofIndex(plain.Model);
        var second = GraphModelMapping.GetHostProofIndex(unselected.Model);

        // Assert
        Assert.Same(GraphHostProofModelIndex.Empty, first);
        Assert.Same(first, second);
        Assert.Empty(first.Entities);
        Assert.Null(first.Find(unselected.Model.FindEntityType(typeof(ProofNode))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_AnEntityWithTheSameClrTypeFromAnotherActualModel_IsNotAnIndexEntry()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "host", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "host", payloadLength: 128));
        var foreign = second.Model.FindEntityType(typeof(ProofNode))!;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(first.Model);
        var actual = index.Find(foreign);

        // Assert
        Assert.Null(actual);
        Assert.NotSame(first.Model, foreign.Model);
        Assert.NotNull(index.Find(first.Model.FindEntityType(typeof(ProofNode))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NonfixedPrivateInstanceProofs_UseTheCompletePublicGraphAddress()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "private"));
        var model = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var proof = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SelectedInstanceProofs");

        var graphAddress = proof.FindProperty("GraphAddress0")!;
        var instance = model.FindEntityType(typeof(ProofScope))!;

        // Assert
        Assert.Equal(
            typeof(SelectedGraph),
            Assert.Single(index.Definitions)
                .AccessType);

        Assert.Equal(s_namesGraphAddress0, proof.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(typeof(Guid), graphAddress.ClrType);
        Assert.Equal(
            instance.FindProperty(nameof(ProofScope.PublicId))!.GetRelationalTypeMapping()
                .StoreType,
            graphAddress.GetRelationalTypeMapping()
                .StoreType);

        Assert.NotEqual(instance.FindPrimaryKey()!.Properties[0].ClrType, graphAddress.ClrType);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_ActualGeneratedAddresses_IncludeIndependentPhysicalNodeKeysAndPropagatedEndpointFKs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host"));
        var model = context.Model;
        var nodeType = model.FindEntityType(typeof(ProofNode))!;
        var edgeType = model.FindEntityType(typeof(ProofEdge))!;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var node = index.Find(nodeType)!;
        var edge = index.Find(edgeType)!;
        var descriptor = index.Definitions.Single();

        // Assert
        var physical = Assert.Single(
            node.GeneratedOutputs,
            output => output.Metadata.Name == nameof(ProofNode.StorageId));

        Assert.Same(nodeType.FindPrimaryKey()!.Properties[0], physical.Metadata);
        Assert.True(physical.OutputRoles.HasFlag(GraphHostProofAddressRole.Physical));
        Assert.DoesNotContain(node.GeneratedOutputs, output => output.Metadata.Name == nameof(ProofNode.PublicId));
        Assert.DoesNotContain(
            node.Properties,
            property => property.Metadata.Name == nameof(ProofNode.UnrelatedComputed));

        Assert.All(
            new[] { nameof(ProofEdge.FromStorageId), nameof(ProofEdge.ToStorageId) },
            name =>
            {
                var output = Assert.Single(edge.GeneratedOutputs, candidate => candidate.Metadata.Name == name);
                Assert.Equal(ValueGenerated.Never, output.Metadata.ValueGenerated);
                Assert.True(output.OutputRoles.HasFlag(GraphHostProofAddressRole.ForeignKey));
            });

        var logical = Assert.Single(
            edge.GeneratedOutputs,
            output => output.Metadata.Name == nameof(ProofEdge.LogicalId));

        Assert.True(logical.OutputRoles.HasFlag(GraphHostProofAddressRole.Logical));
        var source = descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Edge);
        Assert.Equal(
            GraphCreationValueSource.StructuralRole,
            source.CreationProperties.Single(item => item.Property.Name == nameof(ProofEdge.LogicalId))
                .ValueSource);

        Assert.Contains(
            descriptor.NativeFacts!.Properties,
            property => property.EntityName == nodeType.Name
                && property.PropertyName == nameof(ProofNode.StorageId));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetHostProofIndex_PhysicalLocatorFactSelection_CoversNodesHostNodesAndInstances(
        bool hostNodes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host", hostNodes: hostNodes));
        var actual = context.Model;

        // Act
        var index = GraphModelMapping.GetHostProofIndex(actual);
        var definition = index.Definitions.Single();
        var selected = GraphModelFactSelection.SelectedProperties(definition);

        // Assert
        Assert.Contains(
            definition.Sources,
            source => source.Kind
                == (hostNodes
                    ? GraphSourceKind.HostNode
                    : GraphSourceKind.Node));

        Assert.All(
            new[] { typeof(ProofScope), typeof(ProofNode), typeof(ProofEdge) },
            type =>
            {
                var property = actual.FindEntityType(type)!.FindProperty("StorageId")!;
                Assert.Contains(property, selected);
                Assert.Contains(
                    definition.NativeFacts!.Properties,
                    fact => fact.EntityName == property.DeclaringType.Name
                        && fact.PropertyName == property.Name);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_MutableSnapshotsAndSharedColumnAliases_UseTheActualEntryProperty()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host", shared: true));
        var model = context.Model;
        byte[] value = [3, 7];

        // Act
        var index = GraphModelMapping.GetHostProofIndex(model);
        var node = index.Find(model.FindEntityType(typeof(ProofNode))!)!;
        var alias = index.Find(model.FindEntityType(typeof(ProofDetails))!)!;
        var original = node.Properties.Single(property => property.Metadata.Name == nameof(ProofNode.Version));
        var shared = alias.Properties.Single(property => property.Metadata.Name == nameof(ProofDetails.SharedVersion));
        var snapshot = (byte[])shared.SnapshotComparer.Snapshot(value);
        value[0] = 99;

        // Assert
        Assert.Same(
            model.FindEntityType(typeof(ProofDetails))!.FindProperty(nameof(ProofDetails.SharedVersion)),
            shared.Metadata);

        Assert.Same(shared.Metadata.GetValueComparer(), shared.SnapshotComparer);
        Assert.NotSame(original.Metadata, shared.Metadata);
        Assert.NotSame(value, snapshot);
        Assert.Equal(new byte[] { 3, 7 }, snapshot);
        Assert.True(shared.OutputRoles.HasFlag(GraphHostProofAddressRole.Proof));
        Assert.DoesNotContain(alias.Properties, property => property.Metadata.Name == nameof(ProofDetails.Unrelated));
        Assert.Single(alias.Definitions);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_UnconsumedHostPayloadFacets_DoNotChangeTheSelectedManifest()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "host", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "host", payloadLength: 128));

        // Act
        var left = GraphModelMapping.GetHostProofIndex(first.Model);
        var right = GraphModelMapping.GetHostProofIndex(second.Model);
        var firstManifest = GraphManifestCodeGenerator.Generate(left.Definitions);
        var secondManifest = GraphManifestCodeGenerator.Generate(right.Definitions);

        // Assert
        Assert.Equal(firstManifest, secondManifest);
        Assert.Equal(Facts(left), Facts(right));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetHostProofIndex_NewlyConsumedNodePhysicalLocator_RejectsContextCapturedConvertersWithoutEvaluation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var captured = fixture.Create();
        var probe = new MappingCaptureProbe(captured);
        using var context = fixture.Create(model =>
        {
            Configure(model, "host");
            model
                .Entity<ProofNode>()
                .Property(row => row.StorageId)
                .HasConversion(
                    new ValueConverter<long, long>(value => value + probe.Context.TenantId, value => value));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ContextCapture,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, probe.GetterCalls);
        Assert.Equal(0, probe.SnapshotCalls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing-inventory")]
    [InlineData("wrong-inventory-type")]
    [InlineData("inventory-count")]
    [InlineData("duplicate-inventory")]
    [InlineData("foreign-inventory")]
    [InlineData("invalid-access")]
    [InlineData("null-access")]
    [InlineData("wrong-entry-type")]
    [InlineData("duplicate-inventory-token")]
    [InlineData("foreign-inventory-token")]
    [InlineData("non-access-token")]
    [InlineData("unloadable-token")]
    [InlineData("extra-inventory")]
    [InlineData("missing-entry")]
    [InlineData("ordinal-alias")]
    [InlineData("orphan-entry")]
    [InlineData("unknown-version")]
    [InlineData("duplicate-token")]
    [InlineData("record-arity")]
    [InlineData("invalid-json")]
    [InlineData("null-manifest-and-missing-inventory")]
    [InlineData("integer-manifest-and-missing-inventory")]
    public async Task GetHostProofIndex_ActualGeneratedIndex_RejectsMalformedInventoryOrManifestWithoutTypeFallback(
        string fault
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "host"));
        using var compiler = new GraphCompilerDriver();
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        var sources = Generate(ordinary, "GraphAcceptance.InvalidProofIndex");
        var changed = Corrupt(
            sources,
            ordinary.GetService<IDesignTimeModel>()
                .Model,
            services,
            fault);

        var result = await compiler.CompileAsync(
            changed,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = fixture.Create(model: ReadModel(result.Load()));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(context.Model));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.NotEqual(
            sources.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            changed.Values

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
