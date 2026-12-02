namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves genuine native NULL independently of the physical scalar transport profile.</summary>
public sealed partial class GraphNativePhysicalNullTests
{
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePhysicalNullTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses an exact integral tinyint carrier and a scalar without a raw projection.</summary>
    public static TheoryData<string, string> Columns => Cases("Flag", "Time");

    /// <summary>Exercises the actual property, frame, page and held-range owners.</summary>
    public static TheoryData<string, string> Owners => Cases("property", "frame", "page", "range");

    private static TheoryData<string, string> Cases(
        params string[] modes
    )
    {
        var cases = new TheoryData<string, string>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<NullRow>();
        row
            .ToTable("PhysicalNulls")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => value.Id);
        row
            .Property(value => value.Id)
            .ValueGeneratedNever();

        row
            .Property(value => value.Flag)
            .HasColumnType("tinyint(1)");

        row
            .Property(value => value.Time)
            .HasColumnType("datetime(6)");
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `PhysicalNulls` (`Id`, `Flag`, `Time`)
            VALUES (1, NULL, NULL), (2, 2, '2026-10-31 12:34:56.123456')
            """,
            cancellationToken);
    }

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class NullRow : INativeHostEntity
    {
        public NullRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long Id { get; set; }
        public bool? Flag { get; set; }
        public DateTime? Time { get; set; }
    }
}
