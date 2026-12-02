namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>Qualification fingerprints include promoted aliases before model publication.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("missing")]
    public void GraphObservedRelationLayout_LateIncomingPrincipalCarrierDrift_IsRejectedBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            ConfigureLookup,
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                var name = GraphWorksetDescriptor.Name(typeof(LookupGraph).FullName!)
                    + ":Address:"
                    + GraphWorksetDescriptor.Name(typeof(LookupNode).FullName!);

                var carrier = model.FindEntityType(name)!;
                var property = carrier.FindProperty("P0")!;

                if (variant is "alias")
                {
                    property.SetColumnName("ForeignAlias");
                }
                else
                {
                    carrier.RemoveProperty(property);
                }
            })));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.ModelChangedAfterQualification, rejected.Reason);
        Assert.Contains("later convention", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
