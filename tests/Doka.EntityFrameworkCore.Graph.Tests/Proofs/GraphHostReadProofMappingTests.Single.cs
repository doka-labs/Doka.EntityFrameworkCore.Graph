namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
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
}
