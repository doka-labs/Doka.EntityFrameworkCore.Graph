namespace Doka.Graph.Providers.Tests;

/// <summary>Consumes qualified set candidates and their retained references on actual native stores.</summary>
public sealed partial class ProviderSetCandidateTests
{
    private static readonly int[] s_expectedProviderSetCandidate1 = [42, 42, 42];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSetCandidateTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static IEnumerable<TheoryDataRow<string, bool>> Cases()
    {
        var targets = ProviderTarget.Selected();

        // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];

            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    private static GraphScope<long, long, long> Scope(
        ProviderContext host,
        bool candidate
    ) => ProviderSeed
        .Scope(host)
        .WithQueryOptions(
            new GraphQueryOptions
            {
                Algorithms = new GraphAlgorithmOptions
                {
                    ExistentialStrategy = candidate
                        ? GraphExistentialStrategy.CommonReverse
                        : GraphExistentialStrategy.PairRelation,
                    ResultBasisStrategy = candidate
                        ? GraphResultBasisStrategy.Shared
                        : GraphResultBasisStrategy.Direct,
                },
            });
}
