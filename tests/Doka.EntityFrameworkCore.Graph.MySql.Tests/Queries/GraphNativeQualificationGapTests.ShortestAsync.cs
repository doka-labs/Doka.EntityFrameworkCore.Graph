namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeQualificationGapTests
{
    [Theory]
    [MemberData(nameof(PrincipalCases))]
    public async Task ShortestAsync_PhysicalLongPrincipalFailures_AreClassifiedBeforeAGuidPathOrAnswerEscapes(
        string target,
        PrincipalFailure failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        var physical = await SeedJoinedAsync(context, failure, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<JoinedGraph>()
            .InGraph(7)
            .Structural();

        var descriptor = GraphModelMapping.Get(context.Model, typeof(JoinedGraph));
        var edge = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var observation = database.Probe.Observe();

        // Act
        var pathError = await Record.ExceptionAsync(async () =>
            await graph
                .PathsBetween(s_start, s_goal)
                .ShortestAsync(cancellationToken));

        var answerError = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync(s_start, s_goal, cancellationToken));

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, edge.SourceKey!.BindingKind);
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, edge.TargetKey!.BindingKind);
        Assert.Equal(typeof(Guid), edge.TargetKey.CanonicalType);
        Assert.All(edge.TargetKey.DependentForeignKey, component => Assert.Equal(typeof(long), component.ClrType));
        Assert.True(physical.NativeForeignKeys >= 2);
        Assert.Equal(failure is not PrincipalFailure.Missing, physical.Exists);
        Assert.Equal(
            failure switch
            {
                PrincipalFailure.Missing => null,
                PrincipalFailure.WrongScope => 8,
                _ => 7,
            },
            physical.GraphId);

        Assert.Equal(
            failure switch
            {
                PrincipalFailure.Missing => null,
                PrincipalFailure.NonParticipating => false,
                _ => true,
            },
            physical.Participates);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(pathError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(answerError)
                .Reason);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "`PublicId`",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`ToStorageId`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
