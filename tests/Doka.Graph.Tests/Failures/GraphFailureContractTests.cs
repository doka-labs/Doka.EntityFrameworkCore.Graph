namespace Doka.Graph.Tests;

/// <summary>Checks shared failure categories and immutable completed-boundary metadata.</summary>
public sealed class GraphFailureContractTests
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
        var error = Record.Exception(() =>
            new GraphBudgetExceededException(GraphBudgetKind.ExaminedTransitions, limits!, message!));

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
        var error = Record.Exception(() =>
            new GraphBudgetExceededException(GraphBudgetKind.ExaminedTransitions, limits, "Invalid limits."));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(expectedParameter, failure.ParamName);
    }

    [Theory]
    [InlineData(GraphRollbackDisposition.NoRollbackNeededHostUsable)]
    [InlineData(GraphRollbackDisposition.ScopeRolledBackHostUsable)]
    [InlineData(GraphRollbackDisposition.HostRollbackRequired)]
    [InlineData(GraphRollbackDisposition.HostAlreadyRolledBack)]
    [InlineData(GraphRollbackDisposition.Unknown)]
    public void AttachCompletedBoundary_CompletedBoundary_RetainsEachExplicitDisposition(
        GraphRollbackDisposition disposition
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Host failure.");

        // Act
        GraphFailures.AttachCompletedBoundary(primary, disposition, Array.Empty<Exception>());
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(info);
        Assert.Equal(disposition, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.IsType<InvalidOperationException>(primary);
    }

    [Fact]
    public void AttachCompletedBoundary_CleanupSnapshot_PreservesOrderDuplicatesAndOpaqueAggregateIdentity()
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        var first = new InvalidOperationException("First cleanup.");
        var nested = new AggregateException(new InvalidOperationException("Host-owned nested failure."));
        var failures = new List<Exception>
        {
            first,
            nested,
            first,
        };

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.HostRollbackRequired, failures);
        failures.Clear();
        failures.Add(new InvalidOperationException("Later caller mutation."));
        var info = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(info);
        Assert.Collection(
            info.CleanupFailures,
            value => Assert.Same(first, value),
            value => Assert.Same(nested, value),
            value => Assert.Same(first, value));

        Assert.Null(primary.InnerException);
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

    [Fact]
    public void AttachCompletedBoundary_ANewCompletedBoundary_DoesNotMutateAnEarlierCapturedSnapshot()
    {
        // Arrange
        var primary = new InvalidOperationException("Reused primary.");
        var cleanup = new InvalidOperationException("Earlier cleanup.");
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostRollbackRequired,
            new[] { cleanup });

        var earlier = GraphFailures.Inspect(primary)!;

        // Act
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var current = GraphFailures.Inspect(primary);

        // Assert
        Assert.NotNull(current);
        Assert.NotSame(earlier, current);
        Assert.Equal(GraphRollbackDisposition.Unknown, current.Disposition);
        Assert.Empty(current.CleanupFailures);
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, earlier.Disposition);
        Assert.Same(cleanup, Assert.Single(earlier.CleanupFailures));
    }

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

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void AttachCompletedBoundary_InvalidDisposition_DoesNotReplacePreviouslyCompletedFacts(
        int value
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var before = GraphFailures.Inspect(primary);

        // Act
        var error = Record.Exception(() => GraphFailures.AttachCompletedBoundary(
            primary,
            (GraphRollbackDisposition)value,
            Array.Empty<Exception>()));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("disposition", failure.ParamName);
        Assert.Same(before, GraphFailures.Inspect(primary));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttachCompletedBoundary_InvalidCleanupSnapshot_DoesNotReplacePreviouslyCompletedFacts(
        bool nullEntry
    )
    {
        // Arrange
        var primary = new InvalidOperationException("Primary.");
        IReadOnlyList<Exception>? cleanup = nullEntry
            ? new Exception[] { null! }
            : null;

        GraphFailures.AttachCompletedBoundary(primary, GraphRollbackDisposition.Unknown, Array.Empty<Exception>());
        var before = GraphFailures.Inspect(primary);

        // Act
        var error = Record.Exception(() => GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            cleanup!));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error, exactMatch: false);
        Assert.Equal("cleanupFailures", failure.ParamName);
        Assert.Same(before, GraphFailures.Inspect(primary));
    }

    [Fact]
    public void AttachCompletedBoundary_Attachment_RejectsNullPrimary()
    {
        // Arrange
        const GraphRollbackDisposition disposition = GraphRollbackDisposition.Unknown;

        // Act
        var error = Record.Exception(() =>
            GraphFailures.AttachCompletedBoundary(null!, disposition, Array.Empty<Exception>()));

        // Assert
        var failure = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("exception", failure.ParamName);
    }

    [Fact]
    public void AttachCompletedBoundary_Cancellation_RemainsTheSameOriginalWithItsTokenStackAndAttachedCleanup()
    {
        // Arrange
        using var cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        cancellation.Cancel();
        var primary = Assert.IsType<OperationCanceledException>(

            // WHY: Record.Exception observes cancellation synchronously before the cancellation source is disposed.
            // ReSharper disable once AccessToDisposedClosure
            Record.Exception(() => ThrowCancellation(cancellation)));

        var originalStack = primary.StackTrace;
        var cleanup = new InvalidOperationException("Cleanup after cancellation.");

        // Act
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostRollbackRequired,
            new[] { cleanup });

        var error = Record.Exception(() => GraphReadCleanup.Throw(primary));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(cancellation.Token, primary.CancellationToken);
        Assert.NotNull(originalStack);
        Assert.NotNull(primary.StackTrace);
        Assert.StartsWith(originalStack, primary.StackTrace);
        Assert.Same(cleanup, Assert.Single(GraphFailures.Inspect(primary)!.CleanupFailures));
    }

    [Fact]
    public void Throw_RethrowingAnOldException_DoesNotRefreshItsAttachedFacts()
    {
        // Arrange
        var primary = new InvalidOperationException("Earlier operation.");
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Array.Empty<Exception>());

        var previous = GraphFailures.Inspect(primary);

        // Act
        var rethrown = Record.Exception(() => GraphReadCleanup.Throw(primary));
        var info = GraphFailures.Inspect(rethrown!);

        // Assert
        Assert.Same(primary, rethrown);
        Assert.Same(previous, info);
    }

    [Fact]
    public void AttachCompletedBoundary_NativeShapedPrimary_RetainsItsTypeIdentityAndCleanupWithoutAnAggregateWrapper()
    {
        // Arrange
        var primary = new ProbeProviderException();
        var cleanup = new InvalidOperationException("Independent native cleanup.");

        // Act
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.HostAlreadyRolledBack,
            new[] { cleanup });

        var error = Record.Exception(() => GraphReadCleanup.Throw(primary));

        // Assert
        Assert.Same(primary, Assert.IsType<ProbeProviderException>(error));
        Assert.IsType<DbException>(error, exactMatch: false);
        var info = GraphFailures.Inspect(primary)!;
        Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, info.Disposition);
        Assert.Same(cleanup, Assert.Single(info.CleanupFailures));
    }

    [Fact]
    public void Combine_ExistingReadCleanup_StillAggregatesTheOriginalErrors()
    {
        // Arrange
        var primary = new InvalidOperationException("Read failure.");
        var cleanup = new InvalidOperationException("Read cleanup failure.");

        // Act
        var result = GraphReadCleanup.Combine(primary, cleanup);

        // Assert
        var aggregate = Assert.IsType<AggregateException>(result);
        Assert.Collection(
            aggregate.InnerExceptions,
            value => Assert.Same(primary, value),
            value => Assert.Same(cleanup, value));

        Assert.Null(GraphFailures.Inspect(primary));
    }

    private static void ThrowCancellation(
        CancellationTokenSource cancellation
    ) => cancellation.Token.ThrowIfCancellationRequested();

    /// <summary>Supplies a provider-shaped original without adding a provider dependency to Core tests.</summary>
    private sealed class ProbeProviderException : DbException
    {
        internal ProbeProviderException() : base("Native provider marker.") { }
    }
}
