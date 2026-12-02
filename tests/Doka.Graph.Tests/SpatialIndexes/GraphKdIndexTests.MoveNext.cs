namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MoveNext_CancellationAfterFinal_YieldIsObservedBeforeEnumerationCompletes(
        bool radius
    )
    {
        // Arrange
        var index = Create(1, [Point(1, 0)]);
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(new GraphQueryOptions(), cancellation.Token);
        var sequence = radius
            ? index.EnumerateRadius(new double[] { 0 }, 1, scope)
            : index.EnumerateRange(new double[] { 0 }, new double[] { 0 }, scope);

        using var enumerator = sequence.GetEnumerator();

        // Act
        var first = enumerator.MoveNext();
        cancellation.Cancel();

        // WHY: Record.Exception invokes the callback synchronously before the enclosing using scope disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => enumerator.MoveNext());

        // Assert
        Assert.True(first);
        Assert.IsType<OperationCanceledException>(failure);
    }
}
