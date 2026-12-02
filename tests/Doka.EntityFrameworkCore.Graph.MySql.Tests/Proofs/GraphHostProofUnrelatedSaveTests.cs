namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks ordinary EF persistence against a nonempty actual selected-footprint index.</summary>
public sealed partial class GraphHostProofUnrelatedSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostProofUnrelatedSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string, bool> OrdinaryOperations
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();
            string[] operations = ["add", "update", "delete"];

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var operationValue in operations)
                {
                    cases.Add(targets[index].Alias, operationValue, false);
                    cases.Add(targets[index].Alias, operationValue, true);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> SaveModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    private static async Task SeedNode(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`GraphId`, `Id`, `TenantId`, `Enabled`, `Payload`)
            VALUES (101, 11, 1, TRUE, 'before')
            """,
            cancellationToken);
    }

    private static void ConfigureSelected(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node =>
            node.HasVersion(row => row.TenantId)));

        model
            .Entity<OrdinaryRow>()
            .ToTable("RpOrdinaryRows")
            .HasKey(row => row.Id);

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Payload)
            .HasMaxLength(128);
    }

    private static void ConfigureGenerated(
        ModelBuilder model
    )
    {
        ConfigureSelected(model);
        model
            .Entity<NativeNode>()
            .Property(row => row.TenantId)
            .HasComputedColumnSql("CHAR_LENGTH(`Payload`)", stored: true);
    }

    private static void ConfigureCascade(
        ModelBuilder model
    )
    {
        ConfigureSelected(model);
        model
            .Entity<NativeNode>()
            .Property<long?>("OrdinaryParentId");

        model
            .Entity<NativeNode>()
            .HasOne<OrdinaryRow>()
            .WithMany()
            .HasForeignKey("OrdinaryParentId")
            .OnDelete(DeleteBehavior.ClientCascade);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OrdinaryRow
    {
        public long Id { get; set; }
        public string? Payload { get; set; }
    }
}
