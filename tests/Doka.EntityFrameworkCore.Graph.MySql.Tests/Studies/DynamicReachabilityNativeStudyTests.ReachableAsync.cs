namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class DynamicReachabilityNativeStudyTests
{
    /// <summary>Canceled observation discards the previously validated derived index.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachableAsync_CanceledValidation_CannotReturnACachedAnswer(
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
        context.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        await study.ReachableAsync(1, 1, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var error = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, canceled.Token));
        var indexError = Record.Exception(() => { _ = study.Index; });

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.IsType<InvalidOperationException>(indexError);
    }

    /// <summary>Actual Host instance end/reintroduction never turns missing required identity into false.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachableAsync_GraphAndNode_EndReintroductionRechecksActualRequiredInstance(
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

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var study = new NativeDynamicReachabilityStudy(host, (StudyReachabilityStrategy)strategy);

        // Act
        var before = await study.ReachableAsync(1, 1, cancellationToken);
        await host
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7)
            .ExecuteDeleteAsync(cancellationToken);

        await host
            .Set<NativeGraphInstance>()
            .Where(instance => instance.Id == 7)
            .ExecuteDeleteAsync(cancellationToken);

        var missing = await Record.ExceptionAsync(() => study.ReachableAsync(1, 1, cancellationToken));
        var invalidated = Record.Exception(() => { _ = study.Index; });
        host.Add(new NativeGraphInstance { Id = 7 });
        host.Add(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            });

        await host.SaveGraphHostChangesAsync(
            host.SaveChangesAsync,
            cancellationToken);

        var reintroduced = await study.ReachableAsync(1, 1, cancellationToken);

        // Assert
        Assert.True(before);
        Assert.IsType<InvalidOperationException>(missing);
        Assert.IsType<InvalidOperationException>(invalidated);
        Assert.True(reintroduced);
        Assert.Equal(2, study.Refreshes);
    }
}
