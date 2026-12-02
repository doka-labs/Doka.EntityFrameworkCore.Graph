namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void Constructor_ConstructionBudgetFailure_IsNotWrappedBySorting()
    {
        // Arrange
        var points = Generate(1, 31);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 32 };

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            s_order,
            s_equality,
            options,
            CancellationToken.None));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
    }

    [Fact]
    public void Constructor_Construction_ObservesCancellationTriggeredDuringNodeComparison()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();

        // WHY: Construction invokes this comparer synchronously while the cancellation source is still owned.
        // ReSharper disable once AccessToDisposedClosure
        var order = Comparer<NodeReference<int, int>>.Create((left, right) =>
        {
            cancellation.Cancel();

            return left.Key.CompareTo(right.Key);
        });

        var points = Generate(1, 31);
        var cancellationToken = cancellation.Token;

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            order,
            s_equality,
            cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void Constructor_NonfinitePoint_CoordinatesAreRejected(
        double coordinate
    )
    {
        // Arrange
        var reference = Reference(1);

        // Act
        var failure = Record.Exception(() => new GraphKdPoint<int, int>(reference, [coordinate]));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public void Constructor_NonuniqueNodeTieOrder_IsRejected()
    {
        // Arrange
        GraphKdPoint<int, int>[] points = [Point(1, 1), Point(2, 2)];
        var order = Comparer<NodeReference<int, int>>.Create(static (_, _) => 0);

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            order,
            s_equality,
            CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }
}
