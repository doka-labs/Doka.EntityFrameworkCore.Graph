namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1And2 = [1, 2];
    private static readonly string[] s_namesGraphIdStorageId = ["GraphId", "StorageId"];

    private static Func<DateTime, DateTime> OffsetConverter(
        TimeSpan offset
    ) => value => DateTime.SpecifyKind(value - offset, DateTimeKind.Utc);

    private static MappingContext TenantContext(
        OfflineModelFixture fixture,
        long tenant
    )
    {
        MappingContext? owner = null;
        var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("TenantSymbol")));
            model
                .Entity<BasicNode>()

                // WHY: The filter deliberately observes the initialized context owner after model declaration, not
                // its initial null.
                // ReSharper disable once AccessToModifiedClosure
                .HasQueryFilter(row => row.TenantId == owner!.TenantId);
        });

        owner = context;
        context.TenantId = tenant;

        return context;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ForeignOwner
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PayloadOwner
    {
        public long Id { get; set; }
    }
}
