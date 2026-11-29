namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks real process publication rollback after construction and late boundary failures.</summary>
public sealed partial class GraphNodeIndexPublicationTests
{
    /// <summary>Retains before images until completion, disposal and final gate validation all succeed.</summary>
    [Theory]
    [InlineData(false, "scope-complete")]
    [InlineData(false, "unit-complete")]
    [InlineData(false, "unit-dispose")]
    [InlineData(false, "scope-dispose")]
    [InlineData(false, "gate")]
    [InlineData(true, "scope-complete")]
    [InlineData(true, "unit-complete")]
    [InlineData(true, "unit-dispose")]
    [InlineData(true, "scope-dispose")]
    [InlineData(true, "gate")]
    public async Task RunAsync_LateFailure_RestoresBeforeImageAndInvalidatesPublishedReader(
        bool ordered,
        string failurePoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(ordered, cancellationToken);
        var before = fixture.Slot.Generation;
        await using var probe = new Probe(fixture, failurePoint, 1, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => probe.RunAsync(cancellationToken));
        var rejected = await Record.ExceptionAsync(() => ReadAsync(probe.Published[0], cancellationToken));
        var oldCount = await ReadAsync(before!, cancellationToken);

        // Assert
        Assert.NotNull(failure);

        if (failurePoint is "gate")
        {
            Assert.Contains("release its owned gates", failure.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(
                "Injected late publication failure: " + failurePoint,
                Assert.IsType<IOException>(failure)
                    .Message);
        }

        Assert.Single(probe.Published);
        Assert.Same(before, fixture.Slot.Generation);
        Assert.Contains(
            "failed publication boundary",
            Assert.IsType<GraphQueryException>(rejected)
                .Message,
            StringComparison.Ordinal);

        Assert.Equal(2, oldCount);
        Assert.True(probe.Executed);
    }

    /// <summary>Unwinds two successful child publications in reverse order to recover the initial owner.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_SeveralPublications_RestoreTheOriginalGeneration(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(ordered, cancellationToken);
        var before = fixture.Slot.Generation;
        await using var probe = new Probe(fixture, "scope-dispose", 2, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => probe.RunAsync(cancellationToken));
        var first = await Record.ExceptionAsync(() => ReadAsync(probe.Published[0], cancellationToken));
        var second = await Record.ExceptionAsync(() => ReadAsync(probe.Published[1], cancellationToken));

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(2, probe.Published.Count);
        Assert.Same(before, fixture.Slot.Generation);
        Assert.IsType<GraphQueryException>(first);
        Assert.IsType<GraphQueryException>(second);
    }

    /// <summary>Successful completion clears rollback callbacks while leaving the new reader usable.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_SuccessfulBoundary_KeepsPublishedGeneration(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(ordered, cancellationToken);
        var before = fixture.Slot.Generation;
        await using var probe = new Probe(fixture, string.Empty, 1, cancellationToken);

        // Act
        await probe.RunAsync(cancellationToken);
        probe.Boundary.RollbackProcessPublications();
        var count = await ReadAsync(probe.Published[0], cancellationToken);

        // Assert
        Assert.NotSame(before, fixture.Slot.Generation);
        Assert.Equal(2, count);
    }

    /// <summary>Ordinary boundaries keep the optional journal unallocated until an actual index publication.</summary>
    [Fact]
    public void CompleteProcessPublications_UnusedJournal_RemainsNull()
    {
        // Arrange
        var boundary = new Boundary();
        var journal = typeof(GraphRelationalMutationBoundary).GetField(
                "_processRollbacks",
                BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The optional journal backing field is missing.");

        // Act
        boundary.CompleteProcessPublications();
        boundary.RollbackProcessPublications();
        var value = journal.GetValue(boundary);

        // Assert
        Assert.Null(value);
    }

    private static async Task<int> ReadAsync(
        object snapshot,
        CancellationToken cancellationToken
    )
    {
        if (snapshot is GraphKdIndexSnapshot<int, long> spatial)
        {
            return checked((int)await spatial
                .Nearest(new double[] { 0 }, 2)
                .CountAsync(cancellationToken));
        }

        return checked((int)await ((GraphOrderedIndexSnapshot<int, long, long>)snapshot)
            .Enumerate(false)
            .CountAsync(cancellationToken));
    }
}
