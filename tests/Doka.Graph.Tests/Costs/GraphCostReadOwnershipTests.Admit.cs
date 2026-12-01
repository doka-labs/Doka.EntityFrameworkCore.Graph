namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Admit_SharedArcExamination_ChargesRejectedTransitionsExactlyOnce(
        bool sourceCharged
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arc = new GraphArc<int, int>(
            1,
            7,
            EdgeKind.Directed,
            false,
            false,
            true,
            sourceCharged);

        if (sourceCharged)
        {
            execution.AcquireTransition();
        }

        // Act
        var admitted = GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            EqualityComparer<int>.Default,
            0,
            GraphTraversalDirection.Forward,
            in arc,
            execution);

        // Assert
        Assert.False(admitted);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Fact]
    public void Admit_SharedArcExamination_ValidatesProjectionOrientationEvenWhenAdmissionWouldReject()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var arc = new GraphArc<int, int>(
            1,
            7,
            EdgeKind.Directed,
            true,
            false,
            true,
            false);

        // Act
        var error = Record.Exception(() => GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            EqualityComparer<int>.Default,
            0,
            GraphTraversalDirection.Forward,
            in arc,
            execution));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, execution.ExaminedTransitions);
    }
}
