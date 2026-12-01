namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>
    /// A valid FK to another physical row cannot replace the participating original's native witness.
    /// </summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task RebuildAsync_DerivedOwner_DistinguishesNative101And102WithTheSameDecodedLocator(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "UPDATE `SharedRows` SET `Id`=11,`Enabled`=0 WHERE `Partition`='ALPHA' AND `Storage`=102",
            cancellationToken);

        var decoded = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7
                && row.Id == 11
                && row.Partition == "ALPHA")
            .OrderBy(row => row.Storage)
            .Select(row => row.Storage)
            .ToArrayAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var adjacency = binding.Descriptor.Adjacency!;
        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));
        var storage = original
            .ScopedPrincipalTuple
            .Select((property, index) => (property, index))
            .Single(item => item.property.Name == nameof(Detail.Storage))
            .index;

        var ownerRole = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiOwner);
        var ownerType = context.Model.FindEntityType(ownerRole.EntityName)!;
        var owner = new MySqlGraphMutationTable(
            ownerType,
            context.GetService<ISqlGenerationHelper>());

        var physical = owner.Column(original.WitnessTuple[storage].Metadata);
        var identity = $$"""{{owner.Column(owner.Property("S0"))}}=7 AND {{owner.Column(owner.Property("L0"))}}=11""";
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        // Act
        await graph.RebuildAsync(cancellationToken);
        var correct = await graph.ValidateAsync(cancellationToken);
        var before = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{owner.Address}} WHERE {{identity}}""",
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""UPDATE {{owner.Address}} SET {{physical}}=102 WHERE {{identity}}""",
            cancellationToken);

        var after = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{owner.Address}} WHERE {{identity}}""",
            cancellationToken);

        var foreignKeys =
            await MaintenanceFixture.ScalarAsync(context, "SELECT @@FOREIGN_KEY_CHECKS", cancellationToken);

        await using var verification = await context.Database.BeginTransactionAsync(cancellationToken);
        var corrupted = await graph.ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal([100L, 100L], decoded);
        Assert.True(correct.IsValid);
        Assert.Equal(101L, before);
        Assert.Equal(102L, after);
        Assert.Equal(1L, foreignKeys);
        Assert.False(corrupted.IsValid);
        Assert.Contains(corrupted.Findings, finding => finding.Code is GraphValidationCode.DerivedState);
        Assert.Same(verification, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
