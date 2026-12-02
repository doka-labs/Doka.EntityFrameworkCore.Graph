namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public void Constructor_PageProofWithUnknownRequestedCount_IsIncompleteAndHasNoInventedTotal()
    {
        // Arrange
        var page = new GraphPage<string>(["candidate"], null, [new GraphPagePosition("query:order", [1L])]);

        // Act
        var result = new GraphPageExploration<string>(page.Items, page, true, null, GraphStopReason.TransitionLimit);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Same(page, result.ProvenPage);
        Assert.Same(page.Items, result.Candidates);
        Assert.Null(result.ProvenTotalCount);
        Assert.Null(
            Assert.IsType<GraphPage<string>>(result.ProvenPage)
                .TotalCount);
    }

    [Fact]
    public void Constructor_IndependentlyProvedCount_DoesNotInventAnOrderedPage()
    {
        // Arrange
        string[] candidates = ["candidate"];

        // Act
        var result = new GraphPageExploration<string>(candidates, null, true, 83, GraphStopReason.TransitionLimit);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Null(result.ProvenPage);
        Assert.Equal(83, result.ProvenTotalCount);
        Assert.Equal(candidates, result.Candidates);
    }

    [Fact]
    public void Constructor_CompletePageAndCountProofs_MustAgree()
    {
        // Arrange
        var page = new GraphPage<string>([], null, []);

        // Act
        var failure = Record.Exception(() => new GraphPageExploration<string>(
            [],
            page,
            true,
            83,
            GraphStopReason.Completed));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }
}
