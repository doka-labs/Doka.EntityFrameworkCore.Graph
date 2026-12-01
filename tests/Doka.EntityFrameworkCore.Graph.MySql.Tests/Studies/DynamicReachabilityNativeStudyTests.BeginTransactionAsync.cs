namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class DynamicReachabilityNativeStudyTests
{
    /// <summary>Whole-view validation sees executed EF, SQL and Graph writers; rollback is Host-owned.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task BeginTransactionAsync_CurrentNativeView_DetectsOwnWritersAndRestartAfterRollback(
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

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });

        for (var node = 1; node <= 8; node++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = node,
                    Enabled = true,
                });
        }

        context.AddRange(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 2,
                ToId = 3,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 4,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 4,
                ToId = 3,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        List<bool> observations = [];
        long[] forward;
        long[] reverse;
        var selected = (StudyReachabilityStrategy)strategy;

        // Act
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            var study = new NativeDynamicReachabilityStudy(context, selected);
            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 2)
                .ExecuteDeleteAsync(cancellationToken);

            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            await context
                .Set<NativeEdge>()
                .Where(edge => edge.GraphId == 7 && edge.FromId == 4)
                .ExecuteDeleteAsync(cancellationToken);

            // WHY: The still-true cached answer is an actual unsafe integration control: neither
            // DbContext identity nor unchanged transaction identity proves freshness after own writes.
            observations.Add(study.Index.Reachable(1, 3));
            observations.Add(!await study.ReachableAsync(1, 3, cancellationToken));
            var graph = context
                .Graph<NativeDirectedGraph>()
                .InGraph(7L);

            await graph
                .Mutations()
                .AddEdgeAsync(4, 3, cancellationToken);

            observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
            forward = await study.ReachedAsync(1, false, cancellationToken);
            reverse = await study.ReachedAsync(3, true, cancellationToken);
            observations.Add(await study.ReachableAsync(8, 8, cancellationToken));
            _output.WriteLine(
                $"strategy={selected};seed={StudyReachabilityIndex.Seed};"
                + $"nativeValidations={study.Validations};validationRows={study.ValidationRows};"
                + $"refreshes={study.Refreshes};siUpdates={study.MutationUpdates};originalCopies=1;"
                + $"trees={study.Index.TreeCount};representatives={study.Index.RepresentativeCount};"
                + $"reachableEntries={study.Index.RetainedReachableEntries};"
                + $"parentEntries={study.Index.RetainedParentEntries};"
                + $"supportDecisions={study.Index.SupportDecisions};residual={study.Index.ResidualSearches}");

            await transaction.RollbackAsync(cancellationToken);
        }

        await using var restarted = database.CreateContext();
        await using var read =
            await restarted.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var reopened = new NativeDynamicReachabilityStudy(restarted, selected);
        observations.Add(await reopened.ReachableAsync(1, 3, cancellationToken));
        var originals = await restarted
            .Set<NativeEdge>()
            .Where(edge => edge.GraphId == 7)
            .CountAsync(cancellationToken);

        // Assert
        Assert.All(observations, Assert.True);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, forward);
        Assert.Equal(new long[] { 1, 3, 4 }, reverse);
        Assert.Equal(4, originals);
        Assert.Equal(1, reopened.Refreshes);
    }

    /// <summary>Checks a second connection's commit against existing and renewed Host snapshots.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task BeginTransactionAsync_IndependentWriterCommit_RequiresCurrentViewRevalidation(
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

        await using var setup = database.CreateContext();
        setup.Add(new NativeGraphInstance { Id = 7 });
        setup.AddRange(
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

        await setup.SaveChangesAsync(cancellationToken);
        await using var reader = database.CreateContext();
        var study = new NativeDynamicReachabilityStudy(reader, (StudyReachabilityStrategy)strategy);
        bool before;
        bool sameSnapshot;
        bool newSnapshot;

        // Act
        await using (var transaction = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            before = await study.ReachableAsync(1, 2, cancellationToken);
            await using var writer = database.CreateContext();
            writer.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            await writer.SaveChangesAsync(cancellationToken);
            sameSnapshot = await study.ReachableAsync(1, 2, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
        }

        await using (await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            newSnapshot = await study.ReachableAsync(1, 2, cancellationToken);
        }

        // Assert
        Assert.False(before);
        Assert.False(sameSnapshot);
        Assert.True(newSnapshot);
        Assert.Equal(1, study.Refreshes);
        Assert.Equal(1, study.MutationUpdates);
    }
}
