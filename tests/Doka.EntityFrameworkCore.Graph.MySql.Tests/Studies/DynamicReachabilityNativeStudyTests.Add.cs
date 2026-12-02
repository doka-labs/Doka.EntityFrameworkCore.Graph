namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class DynamicReachabilityNativeStudyTests
{
    /// <summary>Tracks actual Host saves and node lifecycle through renewed support input.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task Add_TrackedHostEndpointAndNode_ChangesUseActualSavedInput(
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

        for (var node = 1; node <= 4; node++)
        {
            context.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = node,
                    Enabled = true,
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        List<bool> observations = [];
        var edge = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
            Enabled = true,
        };

        // Act
        observations.Add(!await study.ReachableAsync(1, 2, cancellationToken));
        context.Add(edge);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(await study.ReachableAsync(1, 2, cancellationToken));
        edge.ToId = 3;
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(1, 2, cancellationToken));
        observations.Add(await study.ReachableAsync(1, 3, cancellationToken));
        context.Remove(edge);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(1, 3, cancellationToken));
        var removed = await context
            .Set<NativeNode>()
            .SingleAsync(node => node.GraphId == 7 && node.Id == 2, cancellationToken);

        context.Remove(removed);
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        observations.Add(!await study.ReachableAsync(2, 2, cancellationToken));
        observations.Add(await study.ReachableAsync(1, 1, cancellationToken));

        // Assert
        Assert.All(observations, Assert.True);
        Assert.Equal(2, study.Refreshes);
        Assert.Equal(4, study.MutationUpdates);
    }
}
