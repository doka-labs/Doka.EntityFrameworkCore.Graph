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
    public async Task BeginTransactionAsync_LostProcessAcknowledgement_RevalidatesActualCommittedState(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        bool before;
        bool after;

        // Act
        await using (var initial = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            before = await study.ReachableAsync(1, 2, cancellationToken);
            await initial.RollbackAsync(cancellationToken);
        }

        using var child = Start(context, "lost-ack");
        try
        {
            await child.WaitForExitAsync(cancellationToken);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync(CancellationToken.None);
            }
        }

        await using (await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            after = await study.ReachableAsync(1, 2, cancellationToken);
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
    public async Task ReadLineAsync_ProcessLossBeforeCommit_IsNotAPublishedIndexUpdate(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        using var child = Start(context, "crash-before-commit");

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        string? ready;

        // WHY: Arrange declares reached so the sections stay separate; Act assigns it and Assert reads it.
        // ReSharper disable once JoinDeclarationAndInitializer
        bool reached;

        // Act
        try
        {
            ready = await child.StandardOutput.ReadLineAsync(cancellationToken);
            child.Kill(true);
            await child.WaitForExitAsync(cancellationToken);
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
            cancellationToken);

        var restarted = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        reached = await restarted.ReachableAsync(1, 2, cancellationToken);
        var count = await context
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var replacement = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Mutations()
            .AddEdgeAsync(1, 2, cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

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
        var binary = Path.Combine(
            AppContext.BaseDirectory,
            "StudyWriter",
            "Doka.EntityFrameworkCore.Graph.MySql.StudyWriter.dll");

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
        CancellationToken cancellationToken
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

        await context.SaveChangesAsync(cancellationToken);
    }
}
