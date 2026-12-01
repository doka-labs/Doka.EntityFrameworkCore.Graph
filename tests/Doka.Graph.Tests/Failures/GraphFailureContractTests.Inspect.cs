namespace Doka.Graph.Tests;

public sealed partial class GraphFailureContractTests
{
    [Fact]
    public void Inspect_MissingMetadata_ProvidesNoDisposition()
    {
        // Arrange
        var primary = new GraphException(GraphErrorCode.InvalidData, "Unannotated graph failure.")
        {
            Data = { [nameof(GraphFailureInfo)] = new object() },
        };

        // Act
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.Null(info);
    }

    [Fact]
    public void Inspect_Inspection_DoesNotSearchOrFlattenAnUnrelatedOuterFailure()
    {
        // Arrange
        var inner = new InvalidOperationException("Inner.");
        GraphFailures.AttachCompletedBoundary(inner, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var wrapper = new InvalidOperationException("Outer.", inner);
        var aggregate = new AggregateException(inner);

        // Act
        var wrappedInfo = GraphFailures.Inspect(wrapper);
        var aggregateInfo = GraphFailures.Inspect(aggregate);

        // Assert
        Assert.Null(wrappedInfo);
        Assert.Null(aggregateInfo);
        Assert.Same(inner, wrapper.InnerException);
        Assert.Same(inner, Assert.Single(aggregate.InnerExceptions));
    }

    [Fact]
    public void Inspect_Inspect_RejectsNullException()
    {
        // Arrange
        Exception? primary = null;

        // Act
        var error = Record.Exception(() => GraphFailures.Inspect(primary!));

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("exception", failure.ParamName);
    }
}
