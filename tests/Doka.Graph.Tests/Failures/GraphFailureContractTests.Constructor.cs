namespace Doka.Graph.Tests;

public sealed partial class GraphFailureContractTests
{
    [Theory]
    [InlineData(GraphErrorCode.ConfigurationInvalid)]
    [InlineData(GraphErrorCode.RequiredReferenceMissing)]
    [InlineData(GraphErrorCode.OperationUnsupported)]
    [InlineData(GraphErrorCode.ExecutionPrerequisiteMissing)]
    [InlineData(GraphErrorCode.BudgetExceeded)]
    [InlineData(GraphErrorCode.LifetimeExpired)]
    [InlineData(GraphErrorCode.InvalidPosition)]
    [InlineData(GraphErrorCode.InvalidVersionProof)]
    [InlineData(GraphErrorCode.InvalidData)]
    [InlineData(GraphErrorCode.ResultNotRepresentable)]
    [InlineData(GraphErrorCode.MutationRejected)]
    public void Constructor_AcceptedCode_PreservesMessageAndOriginalCause(
        GraphErrorCode code
    )
    {
        // Arrange
        var cause = new InvalidOperationException("Original cause.");

        // Act
        var failure = new GraphException(code, "Graph-owned failure.", cause);

        // Assert
        Assert.IsType<InvalidOperationException>(failure, exactMatch: false);
        Assert.Equal(code, failure.Code);
        Assert.Equal("Graph-owned failure.", failure.Message);
        Assert.Same(cause, failure.InnerException);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownCode_IsRejected(
        int value
    )
    {
        // Arrange
        var code = (GraphErrorCode)value;

        // Act
        var error = Record.Exception(() => new GraphException(code, "Invalid code."));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("code", failure.ParamName);
    }

    [Fact]
    public void Constructor_NullGraphMessage_IsRejected()
    {
        // Arrange
        const GraphErrorCode code = GraphErrorCode.InvalidData;

        // Act
        var error = Record.Exception(() => new GraphException(code, null!));

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("message", failure.ParamName);
    }

    [Theory]
    [InlineData(GraphReferenceRole.Graph)]
    [InlineData(GraphReferenceRole.Node)]
    [InlineData(GraphReferenceRole.Edge)]
    public void Constructor_RequiredReference_RetainsItsPreciseRole(
        GraphReferenceRole role
    )
    {
        // Arrange
        const string? message = "Required operand is absent.";

        // Act
        var failure = new GraphReferenceException(role, message);

        // Assert
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, failure.Code);
        Assert.Equal(role, failure.Role);
        Assert.Equal(message, failure.Message);
    }

    [Theory]
    [InlineData(GraphCostFailureReason.MissingValue)]
    [InlineData(GraphCostFailureReason.NegativeValue)]
    public void Constructor_CostContract_RetainsItsPreciseReason(
        GraphCostFailureReason reason
    )
    {
        // Arrange
        var expected = reason;

        // Act
        var failure = new GraphCostContractException(reason);

        // Assert
        Assert.Equal(GraphErrorCode.InvalidData, failure.Code);
        Assert.Equal(expected, failure.CostReason);
    }

    [Theory]
    [InlineData(GraphDurationFailureReason.InvalidSection, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.InvalidRate, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.NegativeDuration, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.ConflictingSections, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.MissingDuration, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.NonFifo, GraphErrorCode.InvalidData)]
    [InlineData(GraphDurationFailureReason.NotRepresentable, GraphErrorCode.ResultNotRepresentable)]
    [InlineData(GraphDurationFailureReason.ConflictingSources, GraphErrorCode.InvalidData)]
    public void Constructor_Duration_RetainsContractVersusRepresentationCategories(
        GraphDurationFailureReason reason,
        GraphErrorCode expectedCode
    )
    {
        // Arrange
        var expectedReason = reason;

        // Act
        var failure = new GraphDurationException(reason);

        // Assert
        Assert.Equal(expectedCode, failure.Code);
        Assert.Equal(expectedReason, failure.DurationReason);
    }

    [Theory]
    [InlineData(GraphJourneyFailureReason.ArrivalNotRepresentable)]
    [InlineData(GraphJourneyFailureReason.WitnessNotRepresentable)]
    public void Constructor_Journey_RetainsItsPreciseRepresentationReason(
        GraphJourneyFailureReason reason
    )
    {
        // Arrange
        var expected = reason;

        // Act
        var failure = new GraphJourneyException(reason);

        // Assert
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, failure.Code);
        Assert.Equal(expected, failure.JourneyReason);
    }

    [Fact]
    public void Constructor_NumericRange_RetainsItsSpecificExceptionType()
    {
        // Arrange
        const GraphErrorCode expectedCode = GraphErrorCode.ResultNotRepresentable;

        // Act
        var failure = new GraphCostRangeException();

        // Assert
        Assert.Equal(expectedCode, failure.Code);
        Assert.IsType<GraphException>(failure, exactMatch: false);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Constructor_PublicBudgetFailure_RetainsExactLimitsWithoutClaimingExecutionOwnership(
        GraphBudgetKind budget
    )
    {
        // Arrange
        var limits = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(23),
            MaxExaminedTransitions = 17,
            MaxRetainedSearchStates = 31,
        };

        // Act
        var failure = new GraphBudgetExceededException(budget, limits, "Exact completion was bounded.");

        // Assert
        Assert.Equal(GraphErrorCode.BudgetExceeded, failure.Code);
        Assert.Equal(budget, failure.Budget);
        Assert.Same(limits, failure.EffectiveLimits);
        Assert.Equal("Exact completion was bounded.", failure.Message);
        Assert.Null(failure.ExecutionOwner);
        Assert.False(failure.HasCleanupOrigin);
    }

    [Theory]
    [InlineData(0, "effectiveLimits")]
    [InlineData(1, "message")]
    public void Constructor_PublicBudgetFailure_RejectsNullRequiredArguments(
        int argument,
        string expectedParameter
    )
    {
        // Arrange
        var limits = argument is 0
            ? null
            : new GraphQueryOptions();

        var message = argument is 1
            ? null
            : "Budget failure.";

        // Act
        var error = Record.Exception(()
            => new GraphBudgetExceededException(GraphBudgetKind.ExaminedTransitions, limits!, message!));

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(expectedParameter, failure.ParamName);
    }

    [Theory]
    [InlineData(0, "MaxElapsedTime")]
    [InlineData(1, "MaxExaminedTransitions")]
    [InlineData(2, "MaxRetainedSearchStates")]
    public void Constructor_PublicBudgetFailure_RejectsInvalidEffectiveLimits(
        int dimension,
        string expectedParameter
    )
    {
        // Arrange
        var limits = dimension switch
        {
            0 => new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(-1) },
            1 => new GraphQueryOptions { MaxExaminedTransitions = -1 },
            _ => new GraphQueryOptions { MaxRetainedSearchStates = -1 },
        };

        // Act
        var error = Record.Exception(() => new GraphBudgetExceededException(
            GraphBudgetKind.ExaminedTransitions,
            limits,
            "Invalid limits."));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(expectedParameter, failure.ParamName);
    }

    [Fact]
    public void Constructor_CleanupSnapshot_CannotBeMutatedThroughAListInterface()
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        var cleanup = new InvalidOperationException("Cleanup.");
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, new[] { cleanup });
        var info = GraphFailures.Inspect(primary)!;
        var list = (IList<Exception>)info.CleanupFailures;

        // Act
        var error = Record.Exception(() => list[0] = new InvalidOperationException("Replacement."));

        // Assert
        Assert.IsType<NotSupportedException>(error);
        Assert.Same(cleanup, Assert.Single(info.CleanupFailures));
    }
}
