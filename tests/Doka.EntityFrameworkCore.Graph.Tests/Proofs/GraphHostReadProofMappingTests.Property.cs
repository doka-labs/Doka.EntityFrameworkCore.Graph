namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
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
}
