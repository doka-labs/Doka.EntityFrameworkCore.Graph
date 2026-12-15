namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_FirstEdgesOfTwoInstances_EndsOneGroupWhoseRepetitionSucceeds(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await PrepareInstancesAsync(database, separated: false, cancellationToken);

        // Act
        var failures = await LinkTogetherAsync(database, cancellationToken);
        var victim = failures[0] is null
            ? "second"
            : "first";

        await LinkInstanceAsync(database, victim, static () => Task.CompletedTask, cancellationToken);
        var stored = await StoredInstancesAsync(database, cancellationToken);

        // Assert
        var failure = Assert.Single(failures.OfType<Exception>());
        Assert.Contains(Causes(failure), cause => cause is MySqlException { Number: 1213 });
        Assert.Equal(["first", "second"], stored);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_InstancesSeparatedByStoredEdges_CompletesBothGroups(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await PrepareInstancesAsync(database, separated: true, cancellationToken);

        // Act
        var failures = await LinkTogetherAsync(database, cancellationToken);
        var stored = await StoredInstancesAsync(database, cancellationToken);

        // Assert
        Assert.All(failures, Assert.Null);
        Assert.Equal(["first", "middle", "second"], stored);
    }

    /// <summary>Adds two instances without edges and optionally a third one whose edge lies between them.</summary>
    private static async Task PrepareInstancesAsync(
        NativeDatabase database,
        bool separated,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();
        foreach (var instance in new[] { "first", "middle", "second" })
        {
            await host.Database.ExecuteSqlAsync(
                $"INSERT INTO `Inventory` (`Id`) VALUES ({instance})",
                cancellationToken);

            await host.Database.ExecuteSqlAsync(
                $"INSERT INTO `Member` (`Inventory`, `Id`) VALUES ({instance}, 'A'), ({instance}, 'B')",
                cancellationToken);
        }

        if (separated)
        {
            await host.Database.ExecuteSqlRawAsync(
                "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('middle', 'A', 'B')",
                cancellationToken);
        }
    }

    /// <summary>Lets both groups hold their ranges before either one inserts its edge.</summary>
    private static Task<Exception?[]> LinkTogetherAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        var arrivals = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        return Task.WhenAll(
            Record
                .ExceptionAsync(() => LinkInstanceAsync(database, "first", MeetAsync, cancellationToken))
                .AsTask(),
            Record
                .ExceptionAsync(() => LinkInstanceAsync(database, "second", MeetAsync, cancellationToken))
                .AsTask());

        Task MeetAsync()
        {
            if (Interlocked.Increment(ref arrivals) == 2)
            {
                both.SetResult();
            }

            return both.Task.WaitAsync(cancellationToken);
        }
    }

    private static async Task LinkInstanceAsync(
        NativeDatabase database,
        string instance,
        Func<Task> beforeSave,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        host.Add(
            new Link
            {
                Inventory = instance,
                Source = "A",
                Target = "B",
            });

        var mutations = host
            .Graph<Membership>()
            .InGraph(instance)
            .Structural()
            .Mutations();

        await mutations
            .WithReachabilityDelta(
                mutations
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await beforeSave();
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                static (_, _) => Task.CompletedTask,
                cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<string[]> StoredInstancesAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();

        return await host
            .Set<Link>()
            .Select(link => link.Inventory)
            .Order()
            .ToArrayAsync(cancellationToken);
    }

    private static IEnumerable<Exception> Causes(
        Exception failure
    )
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            yield return cause;
        }
    }
}
