namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Capture_CapturingAForeignExpectedModel_RejectsWithoutOpeningTheActualContext(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var actual = context.Model;
        var foreign = new ModelBuilder().FinalizeModel();
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this foreign-model check before the enclosing context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            _ = GraphContextRental.Capture(context, foreign);
        });

        var rental = GraphContextRental.Capture(context, actual);
        rental.Validate();

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Same(context, rental.Context);
        Assert.Same(actual, context.Model);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(database.Probe.Commands);
    }
}
