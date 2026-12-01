namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Constructor_DirectScopeConstruction_CannotBypassOptionValidation(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var options = OptionsFor(dimension, -1);

        // Act
        var error = Record.Exception(() => new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void Constructor_NullEffectiveOptions_AreRejected()
    {
        // Arrange
        // WHY: Unannotated callers can violate the declared non-null boundary.
        GraphQueryOptions options = null!;

        // Act
        var error = Record.Exception(() => new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ArgumentNullException>(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_AConfiguredElapsedClock_MustHavePositiveFrequency(
        long frequency
    )
    {
        // Arrange
        var clock = new ManualTimeProvider(frequency);
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) };

        // Act
        var error = Record.Exception(() => new GraphExecutionScope(
            options,
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(0, clock.TimestampReads);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void Constructor_UnknownBudgetFailureKinds_AreRejected(
        int kind
    )
    {
        // Arrange
        var invalid = (GraphBudgetKind)kind;

        // Act
        var error = Record.Exception(() =>
            new GraphBudgetExceededException(invalid, new GraphQueryOptions(), "Invalid budget."));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
