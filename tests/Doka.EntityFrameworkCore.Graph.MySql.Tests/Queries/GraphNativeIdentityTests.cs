namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, long, long, bool> CompositeScopes
    {
        get
        {
            var cases = new TheoryData<string, long, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 1, 7, true);
                cases.Add(target.Alias, 2, 7, false);
                cases.Add(target.Alias, 1, 8, false);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ConvertedRepresentations
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "Caf\u00e9");
                cases.Add(target.Alias, "CAFE");
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> NamedPropertyCases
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

    internal static async Task SeedCompositeAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();

        foreach (var scope in new[] { new NativeScopeKey(1, 7), new NativeScopeKey(2, 7), new NativeScopeKey(1, 8) })
        {
            seed.Add(
                new NativeCompositeInstance
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                });

            seed.AddRange(
                new NativeCompositeNode
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                    Kind = 2,
                    Local = "a",
                },
                new NativeCompositeNode
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                    Kind = 9,
                    Local = "b",
                });
        }

        seed.Add(
            new NativeCompositeEdge
            {
                Tenant = 1,
                Graph = 7,
                FromKind = 2,
                FromLocal = "a",
                ToKind = 9,
                ToLocal = "b",
            });

        await seed.SaveChangesAsync(cancellationToken);
    }
}
