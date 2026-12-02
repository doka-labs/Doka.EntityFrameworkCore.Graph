namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Retains an actual Graph frame through later native locking reads after its marker is ready.</summary>
public sealed partial class GraphNativeProtectionReadLifetimeTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeProtectionReadLifetimeTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets held-range, maximum and payload reads with every serialized same-frame transition.</summary>
    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var result = new TheoryData<string, string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var path in new[] { "range", "page", "payload" })
                {
                    foreach (var action in new[] { "effect", "complete", "compensate", "dispose" })
                    {
                        result.Add(targets[index].Alias, path, action);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Gets every serialized transition during original native reader cleanup.</summary>
    public static TheoryData<string, string> CleanupCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var action in new[] { "effect", "complete", "compensate", "dispose" })
                {
                    result.Add(targets[index].Alias, action);
                }
            }

            return result;
        }
    }
}
