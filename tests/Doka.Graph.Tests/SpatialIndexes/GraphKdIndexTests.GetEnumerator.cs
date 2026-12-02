namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetEnumerator_DisposingPartiallyConsumedStream_ReleasesSharedScopeFrontier(
        bool radius
    )
    {
        // Arrange
        var index = Create(
            1,
            Enumerable
                .Range(1, 127)
                .Select(value => Point(value, value))
                .ToArray());

        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 200 },
            CancellationToken.None);

        var sequence = radius
            ? index.EnumerateRadius(new double[] { 0 }, 1000, scope)
            : index.EnumerateRange(new double[] { 0 }, new double[] { 1000 }, scope);

        bool advanced;

        // Act
        using (var enumerator = sequence.GetEnumerator())
        {
            advanced = enumerator.MoveNext();
        }

        // Assert
        Assert.True(advanced);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
