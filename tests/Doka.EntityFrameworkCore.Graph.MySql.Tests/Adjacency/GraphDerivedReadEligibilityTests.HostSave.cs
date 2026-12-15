namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDerivedReadEligibilityTests
{
    /// <summary>Separates standalone and borrowed saves with successful and rolled-back native prefixes.</summary>
    public static TheoryData<string, bool, bool> HostSaveEnvelopes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>One frozen save admits both mapped feature definitions without widening an active frame.</summary>
    [Theory]
    [MemberData(nameof(HostSaveEnvelopes))]
    public async Task ExecuteAsync_ControlledHost_SaveClosesAllSelectedFeatureDefinitionsBeforeNativeEffects(
        string target,
        bool grouped,
        bool rollback
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var host = Context(database, "static", 0);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.AddRange(new Node { Id = 1 }, new Node { Id = 2 });
        host.Add(
            new Edge
            {
                Id = 11,
                Source = 1,
                Target = 2,
                Visibility = 0,
            });

        var marker = new InvalidOperationException("The Host failed after its actual EF save.");
        var calls = 0;
        var saved = 0;

        async Task SaveAsync(
            CancellationToken operationCancellationToken
        ) => saved = await host.SaveGraphHostChangesAsync(
            async saveCancellationToken =>
            {
                calls++;
                var count = await host.SaveChangesAsync(saveCancellationToken);

                if (rollback)
                {
                    throw marker;
                }

                return count;
            },
            operationCancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (grouped)
            {
                await Scope(host)
                    .Mutations()
                    .ExecuteAsync(
                        (_, callbackCancellationToken) => SaveAsync(callbackCancellationToken),
                        cancellationToken);
            }
            else
            {
                await SaveAsync(cancellationToken);
            }
        });

        var nativeNodes = await host
            .Set<Node>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        var nativeEdges = await host
            .Set<Edge>()
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        var graphNodes = await Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        var valid = (await Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken)).IsValid;

        var referenceReachable = failure is null
            && !rollback
            && await host
                .Graph<Reference>()
                .InGraph(1L)
                .Structural()
                .CanReachAsync(1, 2, cancellationToken);

        var derivedReachable = failure is null
            && !rollback
            && await Scope(host)
                .CanReachAsync(1, 2, cancellationToken);

        // Assert
        if (rollback)
        {
            Assert.Same(marker, failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(1, calls);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.True(valid);
        Assert.Equal(
            rollback
                ? 0L
                : 2L,
            nativeNodes);

        Assert.Equal(
            rollback
                ? 0L
                : 1L,
            nativeEdges);

        Assert.Equal(nativeNodes, graphNodes);

        if (rollback)
        {
            Assert.Equal(0, saved);
        }
        else
        {
            Assert.Equal(3, saved);
            Assert.True(referenceReachable);
            Assert.True(derivedReachable);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
