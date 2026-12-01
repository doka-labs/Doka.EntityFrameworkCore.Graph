namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises cleanup failures on real readers at the five native workset observation boundaries.</summary>
public sealed partial class GraphWorksetReaderCleanupTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the existing isolated native database owner.</summary>
    public GraphWorksetReaderCleanupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines each productive reader with independent observation and cleanup failures.</summary>
    public static TheoryData<string, string, string> ObservationFailures
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var stage in new[]
                    {
                        "indexes",
                        "owner",
                        "width",
                        "warnings",
                        "visited",
                    })
                {
                    cases.Add(target.Alias, stage, "read");
                    cases.Add(target.Alias, stage, "cancel");
                    cases.Add(target.Alias, stage, "cleanup");

                    if (stage is "width" or "warnings" or "visited")
                    {
                        cases.Add(target.Alias, stage, "empty");
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises the existing temporary-workset abort boundary after a warning proof fails.</summary>
    public static TheoryData<string, string> WarningFailures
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
                cases.Add(target.Alias, "read");
                cases.Add(target.Alias, "cancel");
                cases.Add(target.Alias, "cleanup");
            }

            return cases;
        }
    }

    /// <summary>Keeps cancellation identity independent from the real test's cleanup token.</summary>
    private static Exception? ReadFailure(
        string schedule
    ) => schedule switch
    {
        "read" => new InvalidOperationException("Original native workset read failure."),
        "cancel" => new OperationCanceledException(
            "Original native workset cancellation.",
            new CancellationToken(true)),
        "cleanup" or "empty" => null,
        _ => throw new InvalidOperationException("Unknown native workset reader failure schedule."),
    };

    /// <summary>Checks the public observation aggregate in original failure order without flattening it.</summary>
    private static void AssertObservation(
        Exception? actual,
        Exception? primary,
        Exception cleanup,
        string stage,
        string schedule
    )
    {
        if (schedule == "cleanup")
        {
            Assert.Same(cleanup, actual);

            return;
        }

        var failures = Assert.IsType<AggregateException>(actual)
            .InnerExceptions;

        Assert.Equal(2, failures.Count);
        Assert.Same(cleanup, failures[1]);

        if (primary is not null)
        {
            Assert.Same(primary, failures[0]);

            return;
        }

        if (stage == "width")
        {
            var qualification = Assert.IsType<GraphQueryException>(failures[0]);
            Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, qualification.Reason);
            Assert.Equal(
                "The native character set did not provide a finite indexed character width.",
                qualification.Message);

            return;
        }

        Assert.Equal(
            stage == "warnings"
                ? "A native workset command returned warnings or no warning proof."
                : "The native visited-existence proof returned no scalar row.",
            Assert.IsType<InvalidOperationException>(failures[0])
                .Message);
    }

    /// <summary>Uses the unchanged native host transaction to prove that the underlying reader was released.</summary>
    private static async Task<int> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }
}
