namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises one real atomic boundary, scoped effects and exact initial-to-final relations.</summary>
public sealed partial class GraphMutationGroupTests
{
    private static readonly long[] s_expectedLong3L = [3L];
    private readonly GraphDatabaseFixture _fixture;

    public GraphMutationGroupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets empty explicit Host saves with and without an ordinary selected proof footprint.</summary>
    public static TheoryData<string, bool> EmptySaveCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets ordinary and selected-model business saves with independent success/failure outcomes.</summary>
    public static TheoryData<string, bool, bool> BusinessCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    private static void ConfigureOrdinaryBusiness(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.Configure(model);
        ConfigureJournal(model);
    }

    private static void ConfigureBusiness(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.ConfigureProof(model);
        ConfigureJournal(model);
    }

    private static void ConfigureJournal(
        ModelBuilder model
    )
    {
        model
            .Entity<GroupBusinessJournal>()
            .ToTable("GroupBusinessJournal")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GroupBusinessJournal>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<GroupBusinessJournal>()
            .Property(row => row.Message)
            .HasMaxLength(80);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GroupBusinessJournal
    {
        public long Id { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
