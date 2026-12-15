namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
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

        var candidateProof = CandidateProof(proof, dependency, candidate);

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

    private static GraphHostReadProofDescriptor CandidateProof(
        GraphHostReadProofDescriptor proof,
        GraphHostReadDependencyDescriptor dependency,
        byte[] candidate
    )
    {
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

        return new GraphHostReadProofDescriptor(
            proof.Name,
            proof.DomainKeyType,
            proof.OwnerPath,
            proof.PrivateOwner,
            proof.SourcePaths,
            [candidateDependency]);
    }
}
