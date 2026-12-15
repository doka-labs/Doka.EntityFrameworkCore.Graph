namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// A Host interceptor may change Graph's native commands before dispatch; Graph compares each command with its
/// prepared envelope, fails the write and leaves the Host rows unchanged.
/// </summary>
public sealed class GraphHostCommandRewriteTests
{
    private const string Ordinary = "AS `wire`";
    private const string Typed = "COALESCE((";
    private const string Witness = "<=>";

    private readonly GraphDatabaseFixture _fixture;

    public GraphHostCommandRewriteTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// The stored endpoint witness is not a prepared envelope; a Host change that keeps its meaning is accepted and the
    /// write completes.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_EquivalentWitnessCommand_StoresTheDuration(
        string target
    )
    {
        // Act
        var run = await ReplaceAsync(target, Witness, command => command.CommandText += " ");

        // Assert
        Assert.Null(run.Failure);
        Assert.Equal(1, run.Rewritten);
        Assert.Equal(TimeSpan.FromMinutes(7), run.Duration);
    }

    /// <summary>Each Host change of a Graph command is rejected with the reason that names it.</summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task ReplaceAsync_HostChangedCommand_IsRejected(
        string target,
        string change,
        string message
    )
    {
        // Arrange
        var (marker, rewrite) = Change(change);

        // Act
        var run = await ReplaceAsync(target, marker, rewrite);

        // Assert
        Assert.NotNull(run.Failure);
        Assert.Equal(message, run.Failure.Message);
        Assert.True(
            run.Failure switch
            {
                GraphQueryException query => query.Reason is GraphQueryFailureReason.QualificationUndetermined,
                GraphMutationRejectedException rejected => rejected.Reason is GraphMutationRejectionReason
                    .StateInvariantViolation,
                _ => false,
            });

        Assert.Equal(1, run.Rewritten);
        Assert.Equal(TimeSpan.FromMinutes(1), run.Duration);
    }

    public static TheoryData<string, string, string> Changes()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(
                target,
                "ordinary-text",
                "The ordinary source command differs from its closed prepared native envelope.");

            cases.Add(target, "ordinary-parameter", "The prepared ordinary source inputs changed before dispatch.");
            cases.Add(target, "typed-parameter", "The typed point parameters changed before dispatch.");
            cases.Add(target, "witness-parameter", "The protected original lost an actual physical endpoint witness.");
            cases.Add(
                target,
                "witness-duplicate",
                "The captured original endpoint tuple resolves to multiple physical principals.");
        }

        return cases;
    }

    private static (string Marker, Action<DbCommand> Rewrite) Change(
        string change
    ) => change switch
    {
        "ordinary-text" => (Ordinary, command => command.CommandText += " "),
        "ordinary-parameter" => (Ordinary, ChangeFirstParameter),
        "typed-parameter" => (Typed, ChangeFirstParameter),
        "witness-parameter" => (Witness, ChangeFirstParameter),
        "witness-duplicate" => (Witness,
            command => command.CommandText = command.CommandText.Replace(
                "`original`.`Id` = @guard1",
                "`original`.`Id` IN (@guard1, 102)",
                StringComparison.Ordinal)),
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
    };

    private static void ChangeFirstParameter(
        DbCommand command
    ) => command.Parameters[0].Value = 424242L;

    /// <summary>
    /// A paged edge query materializes its result in temporary tables; when the Host fails every DROP of them, the
    /// query reports that the Host must abort its work unit and keeps every DROP failure, and without the failure
    /// the page is returned.
    /// </summary>
    [Theory]
    [MemberData(nameof(DropCases))]
    public async Task ToPageAsync_HostFailsTemporaryTableDrop_RequiresHostAbort(
        string target,
        bool failDrop
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphTemporalDestinationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphTemporalDestinationTests.SeedAsync(database, cancellationToken);
        var drops = 0;
        var fault = new HostCommandRewrite(
            "DROP TEMPORARY TABLE",
            _ =>
            {
                drops++;

                if (failDrop)
                {
                    throw new IOException("Host DROP failed.");
                }
            });

        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        GraphPage<long>? page = null;

        // Act
        var failure = await Record.ExceptionAsync(async () => page = await context
            .Graph<GraphTemporalDestinationTests.DestinationGraph>()
            .InGraph(7)
            .Structural()
            .Edges
            .Select(edge => edge.Key)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken));

        // Assert
        if (failDrop)
        {
            var aggregate = Assert.IsType<AggregateException>(failure);
            var state = Assert.IsType<GraphQueryException>(aggregate.InnerExceptions[0]);
            Assert.Equal(GraphQueryFailureReason.CleanupRequiresHostAbort, state.Reason);
            var dropFailures = Assert.IsType<AggregateException>(aggregate.InnerExceptions[1]);
            Assert.All(dropFailures.InnerExceptions, item => Assert.Equal("Host DROP failed.", item.Message));
            Assert.Equal(drops, dropFailures.InnerExceptions.Count);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal([101L], page!.Items);
        }

        Assert.NotEqual(0, drops);
    }

    public static TheoryData<string, bool> DropCases()
    {
        var cases = new TheoryData<string, bool>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, false);
            cases.Add(target, true);
        }

        return cases;
    }

    private async Task<RewriteRun> ReplaceAsync(
        string target,
        string marker,
        Action<DbCommand> change
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphTemporalDestinationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphTemporalDestinationTests.SeedAsync(database, cancellationToken);
        var rewrite = new HostCommandRewrite(marker, change);
        await using var context = database.CreateContext(interceptor: rewrite);
        await using (await context.Database.BeginTransactionAsync(cancellationToken))
        {
            var failure = await Record.ExceptionAsync(() => context
                .Graph<GraphTemporalDestinationTests.DestinationGraph>()
                .InGraph(7)
                .Mutations()
                .Edge(101)
                .WithDurations(GraphTemporalDestinationTests.FixedDuration)
                .ReplaceAsync(TimeSpan.FromMinutes(7), cancellationToken));

            rewrite.Armed = false;
            var duration = await context
                .Set<GraphTemporalDestinationTests.Edge>()
                .Where(row => row.Id == 101)
                .Select(row => row.Duration)
                .SingleAsync(cancellationToken);

            return new RewriteRun(failure, rewrite.Rewritten, duration);
        }
    }

    private sealed record RewriteRun(
        Exception? Failure,
        int Rewritten,
        TimeSpan Duration
    );
}
