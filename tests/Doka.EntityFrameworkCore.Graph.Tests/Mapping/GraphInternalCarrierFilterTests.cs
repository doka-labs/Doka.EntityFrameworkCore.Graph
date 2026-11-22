namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks that internal query carriers cannot narrow an already admitted source population.</summary>
public sealed class GraphInternalCarrierFilterTests
{
    /// <summary>Rejects genuine named and unnamed carrier filters before capture and after qualification.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void GraphInternalCarrierFilter_InternalAddress_FiltersAreRejectedBeforeBinding(
        bool named,
        bool beforeCapture
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(
            GraphAddressCarrierModelTests.ConfigureScalar,
            conventions: conventions => ConfigureFilter(conventions, named, beforeCapture));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("query filter", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Ordinary Host participation predicates remain present on their actual source query.</summary>
    [Fact]
    public void AddressFields_OrdinaryHost_FilterRemainsEffectiveWithUnfilteredInternalCarrier()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            GraphAddressCarrierModelTests.ConfigureScalar(model);
            model
                .Entity<GraphAddressCarrierModelTests.AddressNode>()
                .HasQueryFilter(row => row.Payload != "hidden");
        });

        var definition = OfflineModelFixture.Descriptor<GraphAddressCarrierModelTests.AddressGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode);

        // Act
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        using var command = context
            .Set<GraphAddressCarrierModelTests.AddressNode>()
            .CreateDbCommand();

        // Assert
        Assert.Single(source.Metadata.GetDeclaredQueryFilters());
        Assert.Empty(
            fields[0]
                .Carrier
                .DeclaringType
                .ContainingEntityType
                .GetDeclaredQueryFilters());

        Assert.Contains("Payload", command.CommandText, StringComparison.Ordinal);
        Assert.Contains("hidden", command.CommandText, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void ConfigureFilter(
        ModelConfigurationBuilder conventions,
        bool named,
        bool beforeCapture
    )
    {
        if (beforeCapture)
        {
            conventions.Conventions.Remove<GraphModelCaptureConvention>();
        }

        conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
        {
            var identity = typeof(GraphAddressCarrierModelTests.AddressGraph).FullName!;
            var sourceName = typeof(GraphAddressCarrierModelTests.AddressNode).FullName!;
            var entityName = GraphWorksetDescriptor.Name(identity)
                + ":Address:"
                + GraphWorksetDescriptor.Name(sourceName);

            var carrier = (IMutableEntityType)model.FindEntityType(entityName)!;
            Expression<Func<Dictionary<string, object>, bool>> filter = row => EF.Property<long>(row, "L0") > 0;

            if (named)
            {
                carrier.SetQueryFilter("MaskObservedRows", filter);
            }
            else
            {
                carrier.SetQueryFilter(filter);
            }
        }));

        if (beforeCapture)
        {
            conventions.Conventions.Add(services => new GraphModelCaptureConvention(
                services.GetRequiredService<IEnumerable<IGraphProviderModelPolicy>>(),
                services.GetRequiredService<ITypeMappingSource>()));
        }
    }
}
