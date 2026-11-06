namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Uses an actual second OS process to establish recovery and cross-process freshness boundaries.</summary>
public sealed class DynamicReachabilityProcessStudyTests
{
    private readonly GraphDatabaseFixture _fixture;

    public DynamicReachabilityProcessStudyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the existing target and strategy combinations.</summary>
    public static TheoryData<string, int> Cases => DynamicReachabilityNativeStudyTests.Cases;

    /// <summary>Resolves process exit after native commit through a new native observation.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task LostProcessAcknowledgementRevalidatesActualCommittedState(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        bool before;
        bool after;

        // Act
        await using (var initial = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token))
        {
            before = await study.ReachableAsync(1, 2, token);
            await initial.RollbackAsync(token);
        }

        using var child = Start(context, "lost-ack");
        try
        {
            await child.WaitForExitAsync(token);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }

        await using (var reopened = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token))
        {
            after = await study.ReachableAsync(1, 2, token);
        }

        // Assert
        Assert.False(before);
        Assert.Equal(17, child.ExitCode);
        Assert.True(after);
        Assert.Equal(1, study.MutationUpdates);
    }

    /// <summary>A writer process killed before commit leaves no published relationship after reconnect.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ProcessLossBeforeCommitIsNotAPublishedIndexUpdate(
        string target,
        int strategy
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        using var child = Start(context, "crash-before-commit");
        string? ready;
        bool reached;

        // Act
        try
        {
            ready = await child.StandardOutput.ReadLineAsync(token);
            child.Kill(true);
            await child.WaitForExitAsync(token);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var restarted = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        reached = await restarted.ReachableAsync(1, 2, token);
        var count = await context
            .Set<NativeEdge>()
            .CountAsync(token);

        var replacement = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Mutations()
            .AddEdgeAsync(1, 2, token);

        await transaction.RollbackAsync(token);

        // Assert
        Assert.Equal("uncommitted-ready", ready);
        Assert.False(reached);
        Assert.Equal(0, count);
        Assert.Equal(GraphAddOutcome.Added, replacement.Outcome);
    }

    private static Process Start(
        NativeContext context,
        string mode
    )
    {
        var binary = Path.Combine(AppContext.BaseDirectory, "StudyWriter", "Doka.Graph.Experiments.dll");

        if (!File.Exists(binary))
        {
            throw new InvalidOperationException("Build the .NET 10 study helper before native process studies.");
        }

        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        start.ArgumentList.Add(binary);
        start.ArgumentList.Add(mode);
        start.Environment["DOKA_GRAPH_STUDY_CONNECTION"] = context.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The isolated native fixture has no connection.");

        return Process.Start(start) ?? throw new InvalidOperationException("Native study process did not start.");
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken token
    )
    {
        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            });

        await context.SaveChangesAsync(token);
    }
}
