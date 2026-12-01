namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual Doka EF observations, own writes and Host rollback for each study strategy.</summary>
public sealed partial class DynamicReachabilityNativeStudyTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DynamicReachabilityNativeStudyTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses existing isolated native targets and all five explicitly named study strategies.</summary>
    public static TheoryData<string, int> Cases
    {
        get
        {
            var data = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                for (var strategy = 0; strategy < 5; strategy++)
                {
                    data.Add(targets[index].Alias, strategy);
                }
            }

            return data;
        }
    }

    private static async Task<HashSet<(long Source, long Target)>> PairsAsync(
        NativeDynamicReachabilityStudy study,
        CancellationToken cancellationToken
    )
    {
        var result = new HashSet<(long Source, long Target)>();

        for (var source = 1L; source <= 3; source++)
        {
            var reached = await study.ReachedAsync(source, false, cancellationToken);

            foreach (var target in reached)
            {
                result.Add((source, target));
            }
        }

        return result;
    }
}
