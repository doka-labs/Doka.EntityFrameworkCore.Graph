namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAddressCarrierModelTests
{
    /// <summary>Rejects operational drift even without a layout marker or different CLR/store names.</summary>
    [Theory]
    [InlineData("codec")]
    [InlineData("alias")]
    [InlineData("nullable")]
    [InlineData("missing")]
    public void GraphAddressCarrierModel_LateCarrierOperationalDrift_IsRejectedBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            model =>
            {
                if (variant is "nullable")
                {
                    ConfigureOptional(model, optional: true);
                }
                else
                {
                    ConfigureScalar(model);
                }
            },
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                var origin = model.FindEntityType(
                    variant is "nullable"
                        ? typeof(OptionalDetail)
                        : typeof(AddressEdge))!;

                var identity = (variant is "nullable"
                    ? typeof(OptionalGraph)
                    : typeof(AddressGraph)).FullName!;

                var carrier = model.FindEntityType(
                    GraphWorksetDescriptor.Name(identity)
                    + ":Address:"
                    + GraphWorksetDescriptor.Name(origin.Name))!;

                if (variant is "codec")
                {
                    var property = carrier.FindProperty("L0")!;
                    var mapping = ((IProperty)property).GetRelationalTypeMapping();
                    ((IMutableProperty)property).SetTypeMapping(
                        mapping.WithComposedConverter(
                            new ValueConverter<long, long>(value => value + 1, value => value - 1)));
                }
                else if (variant is "alias")
                {
                    carrier.FindProperty("P0")!.SetColumnName("P2");
                }
                else if (variant is "nullable")
                {
                    carrier.FindProperty("P0")!.SetIsNullable(false);
                }
                else
                {
                    carrier.RemoveProperty(carrier.FindProperty("P0")!);
                }
            })));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context.Model);

        // Assert
        var failure = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(
            variant is "codec"
                ? GraphMappingFailureReason.InvalidManifest
                : GraphMappingFailureReason.ModelChangedAfterQualification,
            failure.Reason);

        Assert.Contains(
            variant is "codec"
                ? "address carrier"
                : "later convention",
            failure.Message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
