namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual admitted EF saves and maintained adjacency in the same Host transaction.</summary>
public sealed partial class GraphAdjacencyHostSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphAdjacencyHostSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the existing selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Gets the existing native and compact adjacency layouts.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Gets separate and shared Host proof stamps.</summary>
    public static TheoryData<string, bool> Proofs => GraphHostProofSaveTests.Compositions;

    /// <summary>Gets tight finite capacities around genuine native envelope acquisition.</summary>
    public static TheoryData<string, int> EnvelopeBudgets
    {
        get
        {
            var cases = new TheoryData<string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 0);
                cases.Add(target.Alias, 2);
                cases.Add(target.Alias, 3);
                cases.Add(target.Alias, 4);
                cases.Add(target.Alias, 5);
                cases.Add(target.Alias, 6);
            }

            return cases;
        }
    }

    /// <summary>Gets caller-assigned and native-generated instance identities.</summary>
    public static TheoryData<string, bool> InstanceKeys => GraphHostProofSaveTests.Compositions;

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool original = false
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            await GraphLocalEdgeMutationTests.SeedAsync(seed, cancellationToken);

            if (original)
            {
                await GraphLocalEdgeMutationTests.SeedOriginalAsync(seed, cancellationToken);
            }

            await using var transaction = await seed.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            await seed
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Structural()
                .RebuildAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        GraphLocalEdgeMutationTests.Configure(model);
        model.HasGraph<GraphLocalEdgeMutationTests.LocalGraph>(graph =>
            graph.Adjacency(storage => storage.ToTables("HostAdj_")));
    }
}
