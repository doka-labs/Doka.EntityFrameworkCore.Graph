namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphObservedRelationLayoutTests
{
    /// <summary>Additional finite metadata does not add fields to an ordinary selected SQL projection.</summary>
    [Fact]
    public void CreateDbCommand_OrdinarySelectedAddressProjection_KeepsOnlyTheRequestedWireFields()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<LookupGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.HostNode);
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var identity = fields.Single(field => field.Origin.Name == nameof(LookupNode.Id))
            .Carrier;

        var locator = fields.Single(field => field.Origin.Name == nameof(LookupNode.StorageId))
            .Carrier;

        var entityName = definition.Workset.AddressEntityName(source.Metadata.Name);
        var table = source.Metadata.GetTableName()!;
        var sql = $$"""
            SELECT 0 AS `Sequence`, {{
                string.Join(
                    ", ",
                    fields.Select(field =>
                        $$"""`{{field.Origin.GetColumnName()}}` AS `{{field.Carrier.Name}}`"""))
            }}
            FROM `{{table}}`
            """;

        var query = context
            .Set<Dictionary<string, object>>(entityName)
            .FromSqlRaw(sql)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, identity.Name),
                StorageId = EF.Property<long>(row, locator.Name),
            });

        // Act
        using var command = query.CreateDbCommand();
        var projection = command.CommandText[..command.CommandText.IndexOf("\nFROM", StringComparison.Ordinal)];

        // Assert
        Assert.Contains($$"""`{{identity.Name}}`""", projection, StringComparison.Ordinal);
        Assert.Contains($$"""`{{locator.Name}}`""", projection, StringComparison.Ordinal);
        Assert.All(
            fields.Where(field => field.Origin.Name is "AltA" or "AltB"),
            field =>
                Assert.DoesNotContain($$"""`{{field.Carrier.Name}}`""", projection, StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
