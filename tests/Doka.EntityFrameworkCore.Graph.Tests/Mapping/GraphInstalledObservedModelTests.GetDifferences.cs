namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInstalledObservedModelTests
{
    /// <summary>Installs only actual consumed sources and preserves operation-scoped physical multiplicity.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetDifferences_InstalledInventory_IsFiniteAndHasNoGlobalSourceOrCanonicalUniqueness(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, installed, "plain", unused: true));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(context);

        // Act
        var entities = definition.Workset.InstalledObservedEntities.ToArray();
        var migration = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(
                null,
                context
                    .GetService<IDesignTimeModel>()
                    .Model
                    .GetRelationalModel());

        var stored = installed
            ? Installed(definition)
            : null;

        // Assert
        Assert.Equal(
            installed
                ? 2
                : 0,
            entities.Length);

        var unused = definition.Sources.Single(source => source.Metadata.ClrType == typeof(UnusedNode));
        Assert.DoesNotContain(entities, entity => entity.Name == definition.Workset.ObservedEntityName(unused.Path));

        Assert.Equal(
            installed
                ? 4
                : 0,
            definition.Workset.NodeStorageEntities.Count());

        Assert.Null(definition.PrivateInstanceProofs);
        Assert.All(definition.Sources, source => Assert.Null(source.PrivateProofs));
        Assert.Empty(definition.HostReadProofs);
        Assert.Empty(definition.Workset.LiteralCarriers);

        if (stored is not null)
        {
            AssertInstalledStorage(definition, stored, entities, migration);
        }
        else
        {
            Assert.DoesNotContain(
                migration.OfType<CreateTableOperation>(),
                table => table.Name.Contains("Observed", StringComparison.Ordinal));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void AssertInstalledStorage(
        GraphModelDescriptor definition,
        GraphInstalledObservedLayout stored,
        IEntityType[] entities,
        IReadOnlyList<MigrationOperation> migration
    )
    {
        Assert.Equal(GraphManifest.StorageFormat, definition.StorageShape!.Format);
        Assert.Equal(s_namesOperationId, stored.Owner.FindPrimaryKey()!.Properties.Select(field => field.Name));

        Assert.Equal(s_namesOperationIdSequence, stored.Rows.FindPrimaryKey()!.Properties.Select(field => field.Name));

        Assert.Single(stored.Rows.GetKeys());
        Assert.All(stored.Rows.GetIndexes(), index => Assert.False(index.IsUnique));
        Assert.Same(stored.SourceIndex, stored.PrincipalIndex);
        Assert.Equal(s_namesL0, stored.SourceIndex.Properties.Select(field => field.Name));
        Assert.Equal(s_namesP0, stored.CanonicalIndex!.Properties.Select(field => field.Name));
        Assert.All(
            stored.Rows.GetIndexes(),
            index => Assert.DoesNotContain(index.Properties, field => field.Name == "OperationId"));

        Assert.Same(
            stored.Owner,
            Assert.Single(stored.Rows.GetForeignKeys())
                .PrincipalEntityType);

        Assert.Equal(
            DeleteBehavior.Cascade,
            Assert.Single(stored.Rows.GetForeignKeys())
                .DeleteBehavior);

        Assert.Equal(
            stored.Observed.Fields.Select(field => field.Carrier.Name),
            stored.StoredFields.Select(field => field.GetColumnName()));

        Assert.All(
            entities.SelectMany(entity => entity.GetProperties()),
            field => Assert.Equal(ValueGenerated.Never, field.ValueGenerated));

        Assert.Contains(
            migration.OfType<CreateTableOperation>(),
            table => table.Name == stored.Rows.GetTableName() && table.UniqueConstraints.Count == 0);
    }
}
