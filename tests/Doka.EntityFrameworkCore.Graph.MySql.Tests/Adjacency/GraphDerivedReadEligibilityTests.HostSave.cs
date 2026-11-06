namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDerivedReadEligibilityTests
{
    /// <summary>Separates standalone and borrowed saves with successful and rolled-back native prefixes.</summary>
    public static TheoryData<string, bool, bool> HostSaveEnvelopes
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>One frozen save admits both mapped feature definitions without widening an active frame.</summary>
    [Theory]
    [MemberData(nameof(HostSaveEnvelopes))]
    public async Task ControlledHostSaveClosesAllSelectedFeatureDefinitionsBeforeNativeEffects(
        string target,
        bool grouped,
        bool rollback
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, token);
        await using var host = Context(database, "static", 0);
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await Scope(host)
            .Maintenance()
            .RebuildAsync(token);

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
            CancellationToken cancellation
        ) => saved = await host.SaveGraphHostChangesAsync(
            async save =>
            {
                calls++;
                var count = await host.SaveChangesAsync(save);

                if (rollback)
                {
                    throw marker;
                }

                return count;
            },
            cancellation);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (grouped)
            {
                await Scope(host)
                    .Mutations()
                    .ExecuteAsync((_, cancellation) => SaveAsync(cancellation), token);
            }
            else
            {
                await SaveAsync(token);
            }
        });

        var nativeNodes = await host
            .Set<Node>()
            .AsNoTracking()
            .LongCountAsync(token);

        var nativeEdges = await host
            .Set<Edge>()
            .AsNoTracking()
            .LongCountAsync(token);

        var graphNodes = await Scope(host)
            .Nodes
            .LongCountAsync(token);

        var valid = (await Scope(host)
            .Maintenance()
            .ValidateAsync(token)).IsValid;

        var referenceReachable = failure is null
            && !rollback
            && await host
                .Graph<Reference>()
                .InGraph(1L)
                .Structural()
                .CanReachAsync(1, 2, token);

        var derivedReachable = failure is null
            && !rollback
            && await Scope(host)
                .CanReachAsync(1, 2, token);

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
