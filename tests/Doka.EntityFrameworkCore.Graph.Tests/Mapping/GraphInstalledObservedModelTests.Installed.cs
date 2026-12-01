namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInstalledObservedModelTests
{
    /// <summary>Preserves the narrow provider-required timestamp default and actual source NULL domains.</summary>
    [Theory]
    [InlineData("timestamp")]
    [InlineData("nullable-timestamp")]
    public void Installed_Timestamp_DefaultsAreRetainedProviderFactsWithoutSourceBusinessProducers(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, true, mode));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(context);

        // Act
        var stored = Installed(definition);
        var ordinal = stored
            .Observed
            .Fields
            .Select((field, index) => (field, index))
            .Single(item => item.field.Origin.Name == nameof(Node.Stamp))
            .index;

        var field = stored.StoredFields[ordinal];
        var fact = definition.NativeFacts!.Properties.Single(value =>
            value.EntityName == stored.Rows.Name && value.PropertyName == field.Name);

        // Assert
        Assert.Equal(mode is "nullable-timestamp", field.IsNullable);
        Assert.Equal(
            mode is "timestamp"
                ? "'2000-01-01 00:00:00'"
                : null,
            fact.ExpectedStagingDefaultSql);

        Assert.Equal(ValueGenerated.Never, field.ValueGenerated);
        Assert.Null(field.FindAnnotation(RelationalAnnotationNames.ComputedColumnSql));
        Assert.Null(field.FindAnnotation(RelationalAnnotationNames.DefaultValue));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
