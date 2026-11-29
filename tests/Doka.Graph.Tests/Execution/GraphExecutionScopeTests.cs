namespace Doka.Graph.Tests;

/// <summary>Checks shared query budgets with deterministic clocks and bounded concurrent reservations.</summary>
public sealed class GraphExecutionScopeTests
{
    /// <summary>Supplies each optional-resolution scenario independently for every budget dimension.</summary>
    public static TheoryData<GraphBudgetKind, long?, long?, long?, long?> ResolutionCases { get; } =
        CreateResolutionCases();

    /// <summary>Supplies exact rational elapsed-time comparisons, including values beyond double precision.</summary>
    public static TheoryData<long, long, long, bool> ElapsedCases { get; } = CreateElapsedCases();

    [Theory]
    [MemberData(nameof(ResolutionCases))]
    public void Resolve_Call_DefaultsAndHardCapsResolveIndependently(
        GraphBudgetKind dimension,
        long? call,
        long? defaults,
        long? hardCap,
        long? expected
    )
    {
        // Arrange
        var requested = OptionsFor(dimension, call);
        var hostDefaults = OptionsFor(dimension, defaults);
        var hardLimits = OptionsFor(dimension, hardCap);

        // Act
        var result = GraphQueryOptions.Resolve(requested, hostDefaults, hardLimits);

        // Assert
        Assert.Equal(expected, ReadLimit(result, dimension));
    }

    [Fact]
    public void Resolve_DifferentDimensions_DoNotReplaceEachOther()
    {
        // Arrange
        var call = new GraphQueryOptions { MaxExaminedTransitions = 20 };
        var defaults = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(30),
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 8,
        };

        var hardLimits = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(10),
            MaxExaminedTransitions = 12,
        };

        // Act
        var result = GraphQueryOptions.Resolve(call, defaults, hardLimits);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(10), result.MaxElapsedTime);
        Assert.Equal(12, result.MaxExaminedTransitions);
        Assert.Equal(8, result.MaxRetainedSearchStates);
    }

    [Fact]
    public void Resolve_NoConfiguration_InventsNoNumericLimit()
    {
        // Arrange
        GraphQueryOptions? call = null;

        // Act
        var result = GraphQueryOptions.Resolve(call);

        // Assert
        Assert.Null(result.MaxElapsedTime);
        Assert.Null(result.MaxExaminedTransitions);
        Assert.Null(result.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Resolve_ResolvingOneDimension_LeavesEveryOtherDimensionAbsent(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var options = OptionsFor(dimension, 7);

        // Act
        var result = GraphQueryOptions.Resolve(options);

        // Assert
        Assert.Equal(
            dimension is GraphBudgetKind.ElapsedTime
                ? TimeSpan.FromTicks(7)
                : null,
            result.MaxElapsedTime);

        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 7L
                : null,
            result.MaxExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 7L
                : null,
            result.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void AcquireTransition_AResolvedCardinalOnlyBudget_DoesNotInventTimeAccounting(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var options = GraphQueryOptions.Resolve(OptionsFor(dimension, 1));
        var scope = new GraphExecutionScope(
            options,
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(1);
        scope.Checkpoint(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(options.MaxElapsedTime);
        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 1L
                : null,
            scope.ExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 1L
                : null,
            scope.RetainedRecords);
    }

    [Theory]
    [InlineData(0, GraphBudgetKind.ElapsedTime)]
    [InlineData(0, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(0, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(1, GraphBudgetKind.ElapsedTime)]
    [InlineData(1, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(1, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(2, GraphBudgetKind.ElapsedTime)]
    [InlineData(2, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(2, GraphBudgetKind.RetainedSearchStates)]
    public void Resolve_InvalidValues_AreRejectedInEveryConfigurationRole(
        int role,
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var invalid = OptionsFor(dimension, -1);
        var call = role == 0
            ? invalid
            : null;

        var defaults = role == 1
            ? invalid
            : null;

        var hardLimits = role == 2
            ? invalid
            : null;

        // Act
        var error = Record.Exception(() => GraphQueryOptions.Resolve(call, defaults, hardLimits));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(ParameterFor(dimension), failure.ParamName);
    }

    [Fact]
    public void Resolve_ACall_OverrideDoesNotHideInvalidHostConfiguration()
    {
        // Arrange
        var call = new GraphQueryOptions { MaxExaminedTransitions = 2 };
        var defaults = new GraphQueryOptions { MaxExaminedTransitions = -1 };

        // Act
        var error = Record.Exception(() => GraphQueryOptions.Resolve(call, defaults));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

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

    [Fact]
    public void Checkpoint_AbsentBudgets_DoNotReadTheClockOrPretendToMeasureUsage()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            GraphQueryOptions.Resolve(),
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Checkpoint(TestContext.Current.CancellationToken);
        scope.AcquireTransition();
        scope.AcquireTransition();
        scope.Retain(long.MaxValue);
        scope.Release(long.MaxValue);

        // Assert
        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void AcquireTransition_ACardinalBudget_DoesNotActivateAnElapsedClock(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            OptionsFor(dimension, 1),
            timeProvider: new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(1);

        // Assert
        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 1L
                : null,
            scope.ExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 1L
                : null,
            scope.RetainedRecords);
    }

    [Fact]
    public void AcquireTransition_TheExactTransitionLimit_StillAllowsTheFinalProofCheckpoint()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.AcquireTransition();
        var proofError = Record.Exception(scope.Checkpoint);
        var nextError = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Null(proofError);
        Assert.Equal(2, scope.ExaminedTransitions);
        var failure = Assert.IsType<GraphBudgetExceededException>(nextError);
        Assert.Equal(GraphErrorCode.BudgetExceeded, failure.Code);
        Assert.Equal(GraphBudgetKind.ExaminedTransitions, failure.Budget);
        Assert.Equal(GraphStopReason.TransitionLimit, failure.StopReason);
    }

    [Fact]
    public void GraphExecutionScope_AZeroTransitionLimit_FailsBeforeTheFirstExamination()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var error = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Equal(0, scope.ExaminedTransitions);
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);
    }

    [Fact]
    public void Retain_RetainedAcquisition_FailsBeforeGrowingBeyondTheExactLimit()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(2);
        scope.Retain(1);
        var proofError = Record.Exception(scope.Checkpoint);
        var nextError = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Null(proofError);
        Assert.Equal(3, scope.RetainedRecords);
        var failure = Assert.IsType<GraphBudgetExceededException>(nextError);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Equal(GraphStopReason.RetainedStateLimit, failure.StopReason);
    }

    [Fact]
    public void Retain_AZeroRecordLimit_AllowsNoNewRecord()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(0);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(0, scope.RetainedRecords);
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);
    }

    [Fact]
    public void Release_ReleasedRecordCapacity_CanBeReusedWithoutResettingTheScope()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(5);

        // Act
        scope.Release(3);
        scope.Retain(3);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(5, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void AcquireTransition_ReleasingRecords_DoesNotRefundExaminedTransitions()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 2,
                MaxRetainedSearchStates = 2,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.AcquireTransition();
        scope.Retain(2);
        scope.Release(2);
        scope.AcquireTransition();
        var error = Record.Exception(scope.AcquireTransition);

        // Assert
        Assert.Equal(2, scope.ExaminedTransitions);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void Examine_SeparateSubphases_ConsumeTheSameTransitionBudget()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        Examine(scope, 2);
        Examine(scope, 2);
        var error = Record.Exception(() => Examine(scope, 1));

        // Assert
        Assert.Equal(4, scope.ExaminedTransitions);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void AcquireTransition_SeparateExecutionScopes_DoNotResumePreviousConsumption()
    {
        // Arrange
        var options = new GraphQueryOptions { MaxExaminedTransitions = 1 };
        var previous = new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        previous.AcquireTransition();

        // Act
        var next = new GraphExecutionScope(
            options,
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        next.AcquireTransition();

        // Assert
        Assert.Equal(1, previous.ExaminedTransitions);
        Assert.Equal(1, next.ExaminedTransitions);
    }

    [Fact]
    public void TryAcquire_AFailedCounterReservation_PreservesThePreviousValueAtLongMaxValue()
    {
        // Arrange
        var counter = new GraphBudgetCounter(long.MaxValue);

        // Act
        var initial = counter.TryAcquire(long.MaxValue - 1);
        var overflowAttempt = counter.TryAcquire(2);
        var afterFailure = counter.Consumed;
        var finalUnit = counter.TryAcquire(1);
        var beyondLimit = counter.TryAcquire(1);

        // Assert
        Assert.True(initial);
        Assert.False(overflowAttempt);
        Assert.Equal(long.MaxValue - 1, afterFailure);
        Assert.True(finalUnit);
        Assert.False(beyondLimit);
        Assert.Equal(long.MaxValue, counter.Consumed);
    }

    [Theory]
    [InlineData(null, 2L, true, null)]
    [InlineData(0L, 1L, false, 0L)]
    [InlineData(1L, 1L, true, 0L)]
    [InlineData(long.MaxValue, long.MaxValue - 1L, true, 1L)]
    public void TryAcquire_RemainingCapacity_PreservesAbsentZeroAndExtremeBounds(
        long? limit,
        long requested,
        bool expectedAcquired,
        long? expectedRemaining
    )
    {
        // Arrange
        var counter = new GraphBudgetCounter(limit);

        // Act
        var acquired = counter.TryAcquire(requested);
        var remaining = counter.Remaining;

        // Assert
        Assert.Equal(expectedAcquired, acquired);
        Assert.Equal(expectedRemaining, remaining);
    }

    [Fact]
    public void GraphExecutionScope_RemainingScopeCapacity_DoesNotReserveOrRefundRecords()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = 10,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.AcquireTransition();
        scope.Retain(3);

        // Act
        var transitions = scope.RemainingTransitions;
        var records = scope.RemainingRetainedRecords;

        // Assert
        Assert.Equal(4, transitions);
        Assert.Equal(7, records);
        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(3, scope.RetainedRecords);
    }

    [Fact]
    public void Release_ReleasedRecords_RestoreOnlyTheRetainedCapacityObservation()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = 10,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.AcquireTransition();
        scope.Retain(3);

        // Act
        scope.Release(2);

        // Assert
        Assert.Equal(9, scope.RemainingRetainedRecords);
        Assert.Equal(4, scope.RemainingTransitions);
        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(1, scope.RetainedRecords);
    }

    [Fact]
    public void Retain_TheRecordScope_DoesNotWrapAtLongMaxValue()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = long.MaxValue },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        scope.Retain(long.MaxValue);
        var error = Record.Exception(() => scope.Retain(1));

        // Assert
        Assert.Equal(long.MaxValue, scope.RetainedRecords);
        Assert.IsType<GraphBudgetExceededException>(error);
    }

    [Fact]
    public void Release_ReleasingMoreRecordsThanOwned_IsRejectedWithoutUnderflow()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(2);

        // Act
        var error = Record.Exception(() => scope.Release(3));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(2, scope.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Release_NegativeRecordCounts_AreRejectedEvenWhenUnbounded(
        bool bounded,
        bool releasing
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = bounded
                    ? 10
                    : null,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var error = Record.Exception(() =>
        {
            if (releasing)
            {
                scope.Release(-1);
            }
            else
            {
                scope.Retain(-1);
            }
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(
            bounded
                ? 0L
                : null,
            scope.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Checkpoint_Cancellation_KeepsItsIdentityBeforeFurtherWorkOrAcquisition(
        int action
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 1,
            },
            cancellation.Token);

        cancellation.Cancel();

        // Act
        var error = Record.Exception(() =>
        {
            switch (action)
            {
                case 0:
                    scope.Checkpoint(TestContext.Current.CancellationToken);
                    break;
                case 1:
                    scope.AcquireTransition();
                    break;
                case 2:
                    scope.Retain(1);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        });

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(0, scope.ExaminedTransitions);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void Cancel_Cleanup_CanReleaseRecordsAfterCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 2 }, cancellation.Token);
        scope.Retain(2);

        // Act
        cancellation.Cancel();
        var releaseError = Record.Exception(() => scope.Release(2));
        var executionError = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(releaseError);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.IsType<OperationCanceledException>(executionError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_Cancellation_StillStopsAcquisitionWhenEveryBudgetIsAbsent(
        bool retaining
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var scope = new GraphExecutionScope(
            GraphQueryOptions.Resolve(),
            new ForbiddenTimeProvider(),
            observations: null,
            cancellationToken: cancellation.Token);

        cancellation.Cancel();

        // Act
        var error = Record.Exception(() =>
        {
            if (retaining)
            {
                scope.Retain(1);
            }
            else
            {
                scope.AcquireTransition();
            }
        });

        // Assert
        var failure = Assert.IsType<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_ATimeOnlyBudget_StillStopsUnboundedCardinalAcquisition(
        bool retaining
    )
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(10);

        // Act
        var error = Record.Exception(() =>
        {
            if (retaining)
            {
                scope.Retain(1);
            }
            else
            {
                scope.AcquireTransition();
            }
        });

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Null(scope.ExaminedTransitions);
        Assert.Null(scope.RetainedRecords);
    }

    [Fact]
    public void Advance_Cleanup_CanReleaseRecordsAfterTheTimeLimit()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 2,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(2);

        // Act
        clock.Advance(10);
        var releaseError = Record.Exception(() => scope.Release(2));
        var executionError = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(releaseError);
        Assert.Equal(0, scope.RetainedRecords);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(executionError)
                .Budget);
    }

    [Fact]
    public void Checkpoint_TimeBeforeScopeConstruction_DoesNotConsumeExecutionBudget()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var options = new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(10) };
        clock.Advance(500);

        // Act
        var scope = new GraphExecutionScope(
            options,
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(9);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(error);
        Assert.Equal(1, clock.FrequencyReads);
        Assert.Equal(2, clock.TimestampReads);
    }

    [Fact]
    public void Advance_ConsumerPauseTime_DoesNotResetAtTheNextCheckpoint()
    {
        // Arrange
        var clock = new ManualTimeProvider();
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxExaminedTransitions = 2,
                MaxRetainedSearchStates = 1,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(2);
        scope.AcquireTransition();
        scope.Retain(1);
        clock.Advance(8);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(1, scope.ExaminedTransitions);
        Assert.Equal(1, scope.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(ElapsedCases))]
    public void GraphExecutionScope_ElapsedLimits_UseExactTimestampRatiosWithoutOverflowOrRounding(
        long frequency,
        long elapsedUnits,
        long limitTicks,
        bool expired
    )
    {
        // Arrange
        var clock = new ManualTimeProvider(frequency);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(limitTicks),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(elapsedUnits);

        // Act
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        if (expired)
        {
            var failure = Assert.IsType<GraphBudgetExceededException>(error);
            Assert.Equal(GraphBudgetKind.ElapsedTime, failure.Budget);
            Assert.Equal(GraphStopReason.ElapsedTimeLimit, failure.StopReason);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Fact]
    public void Advance_OrdinarySignedTimestampWrap_RetainsElapsedTime()
    {
        // Arrange
        var clock = new ManualTimeProvider(timestamp: long.MaxValue - 3);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.Advance(9);
        var before = Record.Exception(scope.Checkpoint);
        clock.Advance(1);
        var atLimit = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.Null(before);
        Assert.IsType<GraphBudgetExceededException>(atLimit);
    }

    [Fact]
    public void SetTimestamp_AnElapsedDeltaBeyondTheSignedRange_DoesNotBecomeNegative()
    {
        // Arrange
        var clock = new ManualTimeProvider(1, long.MinValue);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.MaxValue,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        clock.SetTimestamp(long.MaxValue);
        var error = Record.Exception(scope.Checkpoint);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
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
    [InlineData(0, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(1, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(17, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(128, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(0, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(1, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(17, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(128, GraphBudgetKind.RetainedSearchStates)]
    public async Task Run_ConcurrentSubphases_CannotOverbookTheSharedLimit(
        int limit,
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            OptionsFor(dimension, limit),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var attempts = new Task<bool>[128];

        // Act
        for (var index = 0; index < attempts.Length; index++)
        {
            attempts[index] = Task.Run(() => TryAcquireOne(scope, dimension), TestContext.Current.CancellationToken);
        }

        var outcomes = await Task.WhenAll(attempts);
        var accepted = 0;

        // WHY: Count the completed acquisition outcomes explicitly before asserting the shared limit.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var outcome in outcomes)
        {
            if (outcome)
            {
                accepted++;
            }
        }

        // Assert
        Assert.Equal(limit, accepted);
        Assert.Equal(
            limit,
            dimension is GraphBudgetKind.ExaminedTransitions
                ? scope.ExaminedTransitions
                : scope.RetainedRecords);
    }

    [Fact]
    public async Task Run_ConcurrentOwners_ReleaseTheirOwnCapacityWithoutLostUpdates()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(128);
        var releases = new Task[128];

        // Act
        for (var index = 0; index < releases.Length; index++)
        {
            releases[index] = Task.Run(() => scope.Release(1), TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(releases);

        // Assert
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public async Task WhenAll_ConcurrentDifferentSizeReservations_CannotShareInsufficientCapacity()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var errors = await Task.WhenAll(
            Task.Run(() => Record.Exception(() => scope.Retain(2)), TestContext.Current.CancellationToken),
            Task.Run(() => Record.Exception(() => scope.Retain(3)), TestContext.Current.CancellationToken));

        // Assert
        Assert.NotEqual(errors[0] is null, errors[1] is null);
        Assert.Equal(
            errors[0] is null
                ? 2L
                : 3L,
            scope.RetainedRecords);

        var rejected = Assert.IsType<GraphBudgetExceededException>(errors[0] ?? errors[1]);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, rejected.Budget);
    }

    [Fact]
    public async Task Run_ConcurrentInvalid_ReleaseCannotDriveTheCounterBelowZero()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(1);
        var attempts = new Task<Exception?>[32];

        // Act
        for (var index = 0; index < attempts.Length; index++)
        {
            attempts[index] = Task.Run(
                () => Record.Exception(() => scope.Release(1)),
                TestContext.Current.CancellationToken);
        }

        var errors = await Task.WhenAll(attempts);
        var released = 0;
        var rejected = 0;

        foreach (var error in errors)
        {
            if (error is null)
            {
                released++;
            }
            else if (error is InvalidOperationException)
            {
                rejected++;
            }
        }

        // Assert
        Assert.Equal(1, released);
        Assert.Equal(31, rejected);
        Assert.Equal(0, scope.RetainedRecords);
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

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void IsOwnedBudgetFailure_ActualBudgetFailure_BelongsOnlyToItsOriginatingExecution(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var captured = CaptureActualBudgetFailure(dimension);
        var other = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var ownedByOrigin = captured.Execution.IsOwnedBudgetFailure(captured.Failure);
        var ownedByOther = other.IsOwnedBudgetFailure(captured.Failure);

        // Assert
        Assert.True(ownedByOrigin);
        Assert.False(ownedByOther);
        Assert.Same(captured.Execution, captured.Failure.ExecutionOwner);
        Assert.Equal(dimension, captured.Failure.Budget);
        Assert.Equal(0, ReadLimit(captured.Failure.EffectiveLimits, dimension));
        Assert.Equal(
            dimension is GraphBudgetKind.ElapsedTime
                ? TimeSpan.Zero
                : null,
            captured.Failure.EffectiveLimits.MaxElapsedTime);

        Assert.Equal(
            dimension is GraphBudgetKind.ExaminedTransitions
                ? 0L
                : null,
            captured.Failure.EffectiveLimits.MaxExaminedTransitions);

        Assert.Equal(
            dimension is GraphBudgetKind.RetainedSearchStates
                ? 0L
                : null,
            captured.Failure.EffectiveLimits.MaxRetainedSearchStates);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void IsOwnedBudgetFailure_IndependentlyCreatedBudgetMarkers_BelongToNoExecution(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var marker = new GraphBudgetExceededException(
            dimension,
            OptionsFor(dimension, 0),
            "Independent budget marker.");

        var execution = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var owned = execution.IsOwnedBudgetFailure(marker);

        // Assert
        Assert.False(owned);
        Assert.Null(marker.ExecutionOwner);
    }

    [Fact]
    public void CreateBudgetExceededException_OwnedCapacityError_DoesNotRecheckCancellationOrRequireAnEmptyBudget()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var limits = new GraphQueryOptions { MaxRetainedSearchStates = 2 };
        var execution = new GraphExecutionScope(limits, cancellation.Token);
        execution.Retain(1);
        cancellation.Cancel();

        // Act
        var failure = execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        var owned = execution.IsOwnedBudgetFailure(failure);
        var remaining = execution.RemainingRetainedRecords;
        execution.Release(1);

        // Assert
        Assert.True(owned);
        Assert.Same(execution, failure.ExecutionOwner);
        Assert.Same(limits, failure.EffectiveLimits);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
        Assert.Equal(1, remaining);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    public void Advance_ActualFailure_RetainsTheSameResolvedCallDefaultAndHardLimits(
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var call = new GraphQueryOptions { MaxExaminedTransitions = 3 };
        var defaults = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(30),
            MaxExaminedTransitions = 7,
            MaxRetainedSearchStates = 5,
        };

        var hard = new GraphQueryOptions
        {
            MaxElapsedTime = TimeSpan.FromTicks(20),
            MaxExaminedTransitions = 2,
            MaxRetainedSearchStates = 4,
        };

        var resolved = GraphQueryOptions.Resolve(call, defaults, hard);
        var clock = new ManualTimeProvider();
        var execution = new GraphExecutionScope(
            resolved,
            timeProvider: clock,
            observations: null,
            cancellationToken: cancellationToken);

        // Act
        var error = Record.Exception(() =>
        {
            switch (dimension)
            {
                case GraphBudgetKind.ElapsedTime:
                    clock.Advance(20);
                    execution.Checkpoint(cancellationToken);

                    break;

                case GraphBudgetKind.ExaminedTransitions:
                    execution.AcquireTransition();
                    execution.AcquireTransition();
                    execution.AcquireTransition();

                    break;

                case GraphBudgetKind.RetainedSearchStates:
                    execution.Retain(5);

                    break;
                default:
                    // WHY: Each theory case must trigger one of the declared execution-budget boundaries.
                    throw new ArgumentOutOfRangeException(
                        nameof(dimension),
                        dimension,
                        "The theory budget dimension is unsupported.");
            }
        });

        // Assert
        var failure = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(dimension, failure.Budget);
        Assert.Same(resolved, failure.EffectiveLimits);
        Assert.Same(execution, failure.ExecutionOwner);
        Assert.Equal(TimeSpan.FromTicks(20), failure.EffectiveLimits.MaxElapsedTime);
        Assert.Equal(2, failure.EffectiveLimits.MaxExaminedTransitions);
        Assert.Equal(4, failure.EffectiveLimits.MaxRetainedSearchStates);
        Assert.True(execution.IsEligibleBudgetStop(failure));
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void AttachCompletedBoundary_BoundaryMetadata_CannotEraseOwnedBudgetCleanupOrigin()
    {
        // Arrange
        var captured = CaptureActualBudgetFailure(GraphBudgetKind.RetainedSearchStates);
        var limits = captured.Failure.EffectiveLimits;
        captured.Failure.MarkCleanupOrigin();

        // Act
        GraphFailures.AttachCompletedBoundary(
            captured.Failure,
            GraphRollbackDisposition.Unknown,
            Array.Empty<Exception>());

        var owned = captured.Execution.IsOwnedBudgetFailure(captured.Failure);
        var eligible = captured.Execution.IsEligibleBudgetStop(captured.Failure);

        // Assert
        Assert.True(owned);
        Assert.False(eligible);
        Assert.True(captured.Failure.HasCleanupOrigin);
        Assert.Same(captured.Execution, captured.Failure.ExecutionOwner);
        Assert.Same(limits, captured.Failure.EffectiveLimits);
        Assert.Equal(GraphRollbackDisposition.Unknown, GraphFailures.Inspect(captured.Failure)!.Disposition);
    }

    [Theory]
    [InlineData(null, 0L, true, null, null)]
    [InlineData(null, long.MaxValue, true, null, null)]
    [InlineData(0L, 0L, true, 0L, 0L)]
    [InlineData(0L, 1L, false, null, 0L)]
    [InlineData(3L, 2L, true, 2L, 2L)]
    [InlineData(3L, 4L, false, null, 0L)]
    [InlineData(long.MaxValue, long.MaxValue, true, long.MaxValue, long.MaxValue)]
    public void TryAcquire_CapturedCounterResultAndLegacyWrapper_AgreeAtUnmeasuredZeroAndExactBounds(
        long? limit,
        long count,
        bool expectedSuccess,
        long? expectedResult,
        long? expectedConsumed
    )
    {
        // Arrange
        var captured = new GraphBudgetCounter(limit);
        var legacy = new GraphBudgetCounter(limit);

        // Act
        var success = captured.TryAcquire(count, out var resultingCount);
        var oldSuccess = legacy.TryAcquire(count);

        // Assert
        Assert.Equal(expectedSuccess, success);
        Assert.Equal(expectedSuccess, oldSuccess);
        Assert.Equal(expectedResult, resultingCount);
        Assert.Equal(expectedConsumed, captured.Consumed);
        Assert.Equal(expectedConsumed, legacy.Consumed);
    }

    [Fact]
    public void TryAcquire_CapturedAcquisitionResult_SurvivesAnIndependentOwnersLaterRelease()
    {
        // Arrange
        var counter = new GraphBudgetCounter(8);
        Assert.True(counter.TryAcquire(5));

        // Act
        var acquired = counter.TryAcquire(3, out var committed);
        counter.Release(5);
        var current = counter.Consumed;
        var zero = counter.TryAcquire(0, out var zeroResult);
        counter.Release(3);

        // Assert
        Assert.True(acquired);
        Assert.Equal(8, committed);
        Assert.Equal(3, current);
        Assert.True(zero);
        Assert.Equal(3, zeroResult);
        Assert.Equal(8, committed);
        Assert.Equal(0, counter.Consumed);
    }

    [Fact]
    public void TryAcquire_FailedCapturedAcquisition_CannotWrapOrReportACommittedCount()
    {
        // Arrange
        var counter = new GraphBudgetCounter(long.MaxValue);
        Assert.True(counter.TryAcquire(long.MaxValue - 1, out var initial));

        // Act
        var overflow = counter.TryAcquire(2, out var failed);
        var final = counter.TryAcquire(1, out var atLimit);
        var excess = counter.TryAcquire(1, out var beyond);

        // Assert
        Assert.Equal(long.MaxValue - 1, initial);
        Assert.False(overflow);
        Assert.Null(failed);
        Assert.True(final);
        Assert.Equal(long.MaxValue, atLimit);
        Assert.False(excess);
        Assert.Null(beyond);
        Assert.Equal(long.MaxValue, counter.Consumed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryAcquire_NegativeCapturedCounts_AreRejectedWithoutChangingMeasurement(
        bool measured
    )
    {
        // Arrange
        var counter = new GraphBudgetCounter(
            measured
                ? 3
                : null);

        // Act
        var error = Record.Exception(() => counter.TryAcquire(-1, out _));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(
            measured
                ? 0L
                : null,
            counter.Consumed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(10L)]
    public void Retain_RetainedPeak_PreservesUnmeasuredAndMeasuredZeroWithoutTrackingTransitions(
        long? cap
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cap,
                MaxExaminedTransitions = 3,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var initial = execution.PeakRetainedRecords;

        // Act
        execution.Retain(0);
        execution.AcquireTransition();
        execution.AcquireTransition();
        execution.AcquireTransition();

        // Assert
        Assert.Equal(
            cap is null
                ? null
                : 0L,
            initial);

        Assert.Equal(initial, execution.PeakRetainedRecords);
        Assert.Equal(
            cap is null
                ? null
                : 0L,
            execution.RetainedRecords);

        Assert.Equal(3, execution.ExaminedTransitions);
    }

    [Fact]
    public void Retain_UnmeasuredRetainedPeak_RemainsNullAcrossRepeatedExtremeAcquisitions()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        execution.Retain(long.MaxValue);
        execution.Retain(long.MaxValue);
        execution.Release(long.MaxValue);
        execution.Release(long.MaxValue);

        // Assert
        Assert.Null(execution.RetainedRecords);
        Assert.Null(execution.PeakRetainedRecords);
    }

    [Fact]
    public void Release_RetainedPeak_IsMonotonicAcrossReleaseReuseAndDeniedAcquisition()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 6 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(2);
        var first = execution.PeakRetainedRecords;
        execution.Retain(3);
        var second = execution.PeakRetainedRecords;

        // Act
        execution.Release(4);
        var afterRelease = execution.PeakRetainedRecords;
        execution.Retain(5);
        var largest = execution.PeakRetainedRecords;
        execution.Release(6);
        execution.Retain(1);
        execution.Release(1);
        var denied = Record.Exception(() => execution.Retain(7));

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(5, second);
        Assert.Equal(5, afterRelease);
        Assert.Equal(6, largest);
        Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.Equal(6, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Retain_RetainedPeak_SupportsLongMaxValueWithoutAdditionOrResetOnRelease()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = long.MaxValue,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        execution.Retain(long.MaxValue);
        var denied = Record.Exception(() => execution.Retain(1));
        execution.Release(long.MaxValue);
        execution.Retain(0);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(denied);
        Assert.Equal(long.MaxValue, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Append_WholeScopePeak_IncludesARealBatchThatWasCreatedAndDisposedBetweenObservations()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var before = execution.RetainedRecords;

        // Act
        using (var batch = new GraphJourneyWindowBatch(execution, 2))
        {
            batch.Append(0, 1);
            batch.Append(2, 3);
        }

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(3, execution.PeakRetainedRecords);
    }

    [Fact]
    public void Append_WholeScopePeak_IncludesTheActualPendingProjectionBeforeFailedConstructionCompensatesIt()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var batch = new GraphJourneyWindowBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(2, 1));
        var afterCompensation = execution.RetainedRecords;
        batch.Dispose();

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(1, afterCompensation);
        Assert.Equal(2, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_CancellationOrTimeFailureBeforeAcquisition_CannotRaisePeakOrPreventRelease(
        bool elapsed
    )
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new ManualTimeProvider();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 5,
                MaxElapsedTime = elapsed
                    ? TimeSpan.FromTicks(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        execution.Retain(2);

        if (elapsed)
        {
            clock.Advance(1);
        }
        else
        {
            cancellation.Cancel();
        }

        // Act
        var error = Record.Exception(() => execution.Retain(3));
        var retained = execution.RetainedRecords;
        execution.Release(2);

        // Assert
        if (elapsed)
        {
            Assert.Equal(
                GraphBudgetKind.ElapsedTime,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
        else
        {
            Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        }

        Assert.Equal(2, retained);
        Assert.Equal(2, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitAsync_ConcurrentHeldOwners_PublishTheirExactCombinedPeakBeforeTheyRelease(
        bool mixed
    )
    {
        // Arrange
        const int owners = 32;
        var counts = new int[owners];
        var total = 0;

        for (var index = 0; index < owners; index++)
        {
            counts[index] = mixed
                ? index % 3 + 1
                : 1;

            total += counts[index];
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = total },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        var arrived = 0;
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new Task[owners];

        for (var index = 0; index < owners; index++)
        {
            var count = counts[index];
            tasks[index] = Task.Run(
                async () =>
                {
                    var acquired = false;

                    try
                    {
                        try
                        {
                            execution.Retain(count);
                            acquired = true;
                        }
                        finally
                        {
                            if (Interlocked.Increment(ref arrived) == owners)
                            {
                                held.TrySetResult();
                            }
                        }

                        await release.Task.WaitAsync(cancellationToken);
                    }
                    finally
                    {
                        if (acquired)
                        {
                            execution.Release(count);
                        }
                    }
                },
                cancellationToken);
        }

        long? heldRecords;
        long? heldPeak;

        // Act
        try
        {
            await held.Task.WaitAsync(cancellationToken);
            heldRecords = execution.RetainedRecords;
            heldPeak = execution.PeakRetainedRecords;
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(tasks);

        // Assert
        Assert.Equal(total, heldRecords);
        Assert.Equal(total, heldPeak);
        Assert.Equal(total, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Retain_AnAbsentCollector_KeepsTheExistingCounterAndFailureAuthorityWithoutObservationStorage()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            TestContext.Current.CancellationToken);

        // Act
        execution.Retain(1, GraphRetainedRole.LabelPayload);
        var error = Record.Exception(() => execution.Retain(1, GraphRetainedRole.ProjectionRow));
        execution.Release(1, GraphRetainedRole.LabelPayload);

        // Assert
        Assert.Null(execution.Observations);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, execution.PeakRetainedRecords);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.True(execution.IsEligibleBudgetStop(budget));
    }

    [Fact]
    public void ReleaseMany_UnobservedGroupedCleanup_UsesTheOriginalSingleTotalAndRetainsTheExistingPrimary()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            TestContext.Current.CancellationToken);

        execution.Retain(3);
        var marker = new IOException("already failed");

        // Act
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(1, GraphRetainedRole.ProjectionBatch),
            new(2, GraphRetainedRole.ProjectionRow),
        ];

        var failure = GraphReadCleanup.ReleaseMany(execution, releases, marker);

        // Assert
        Assert.Same(marker, failure);
        Assert.Null(execution.Observations);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(3, execution.PeakRetainedRecords);
    }

    /// <summary>Captures a real earlier execution failure without constructing a substitute source error.</summary>
    internal static (GraphExecutionScope Execution, GraphBudgetExceededException Failure) CaptureActualBudgetFailure(
        GraphBudgetKind dimension
    )
    {
        var execution = new GraphExecutionScope(
            OptionsFor(dimension, 0),
            timeProvider: new ManualTimeProvider(),
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        try
        {
            switch (dimension)
            {
                case GraphBudgetKind.ElapsedTime:
                    execution.Checkpoint();

                    break;

                case GraphBudgetKind.ExaminedTransitions:
                    execution.AcquireTransition();

                    break;

                case GraphBudgetKind.RetainedSearchStates:
                    execution.Retain(1);

                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(dimension));
            }
        }
        catch (GraphBudgetExceededException failure) when (failure.Budget == dimension)
        {
            return (execution, failure);
        }

        throw new InvalidOperationException("The earlier zero-budget execution unexpectedly acquired capacity.");
    }

    /// <summary>Builds explicit arithmetic expectations independently of the resolver implementation.</summary>
    private static TheoryData<GraphBudgetKind, long?, long?, long?, long?> CreateResolutionCases()
    {
        var dimensions = new[]
        {
            GraphBudgetKind.ElapsedTime, GraphBudgetKind.ExaminedTransitions, GraphBudgetKind.RetainedSearchStates,
        };

        var inputs = new (long? Call, long? Default, long? Cap, long? Expected)[]
        {
            (null, null, null, null),
            (null, 10, null, 10),
            (4, 10, null, 4),
            (20, 10, 15, 15),
            (2, 10, 15, 2),
            (null, 10, 15, 10),
            (null, 20, 15, 15),
            (null, null, 15, 15),
            (null, 0, 15, 0),
            (null, 20, 0, 0),
            (0, 20, 15, 0),
            (long.MaxValue, null, long.MaxValue, long.MaxValue),
        };

        var result = new TheoryData<GraphBudgetKind, long?, long?, long?, long?>();

        foreach (var dimension in dimensions)
        {
            foreach (var input in inputs)
            {
                result.Add(dimension, input.Call, input.Default, input.Cap, input.Expected);
            }
        }

        return result;
    }

    /// <summary>Specifies rational boundaries directly, including the first integer lost by double.</summary>
    private static TheoryData<long, long, long, bool> CreateElapsedCases() => new()
    {
        { TimeSpan.TicksPerSecond, 0, 0, true },
        { TimeSpan.TicksPerSecond, 9, 10, false },
        { TimeSpan.TicksPerSecond, 10, 10, true },
        { TimeSpan.TicksPerSecond, 11, 10, true },
        { 3, 1, 3_333_333, true },
        { 3, 1, 3_333_334, false },
        { 20_000_000, 1, 1, false },
        { 20_000_000, 2, 1, true },
        { TimeSpan.TicksPerSecond, 9_007_199_254_740_992, 9_007_199_254_740_993, false },
        { TimeSpan.TicksPerSecond, 9_007_199_254_740_993, 9_007_199_254_740_993, true },
        { TimeSpan.TicksPerSecond, long.MaxValue - 1, long.MaxValue, false },
        { TimeSpan.TicksPerSecond, long.MaxValue, long.MaxValue, true },
        { long.MaxValue, long.MaxValue - 1, TimeSpan.TicksPerSecond, false },
        { long.MaxValue, long.MaxValue, TimeSpan.TicksPerSecond, true },
        { long.MaxValue, long.MaxValue, long.MaxValue, false },
        { 1, long.MaxValue, long.MaxValue, true },
    };

    /// <summary>Creates one selected dimension without configuring unrelated limits.</summary>
    private static GraphQueryOptions OptionsFor(
        GraphBudgetKind dimension,
        long? value
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => new GraphQueryOptions
        {
            MaxElapsedTime = value is { } ticks
                ? TimeSpan.FromTicks(ticks)
                : null,
        },
        GraphBudgetKind.ExaminedTransitions => new GraphQueryOptions { MaxExaminedTransitions = value },
        GraphBudgetKind.RetainedSearchStates => new GraphQueryOptions { MaxRetainedSearchStates = value },
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Observes one dimension in integral units for shared configuration scenarios.</summary>
    private static long? ReadLimit(
        GraphQueryOptions options,
        GraphBudgetKind dimension
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => options.MaxElapsedTime?.Ticks,
        GraphBudgetKind.ExaminedTransitions => options.MaxExaminedTransitions,
        GraphBudgetKind.RetainedSearchStates => options.MaxRetainedSearchStates,
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Names the public invalid configuration field independently of the error message.</summary>
    private static string ParameterFor(
        GraphBudgetKind dimension
    ) => dimension switch
    {
        GraphBudgetKind.ElapsedTime => nameof(GraphQueryOptions.MaxElapsedTime),
        GraphBudgetKind.ExaminedTransitions => nameof(GraphQueryOptions.MaxExaminedTransitions),
        GraphBudgetKind.RetainedSearchStates => nameof(GraphQueryOptions.MaxRetainedSearchStates),
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    /// <summary>Represents repeated attempts from distinct algorithm stages without resetting their scope.</summary>
    private static void Examine(
        GraphExecutionScope scope,
        int count
    )
    {
        for (var index = 0; index < count; index++)
        {
            scope.AcquireTransition();
        }
    }

    /// <summary>Captures only the intended bounded stop; unexpected concurrent errors still fail the test.</summary>
    private static bool TryAcquireOne(
        GraphExecutionScope scope,
        GraphBudgetKind dimension
    )
    {
        try
        {
            if (dimension is GraphBudgetKind.ExaminedTransitions)
            {
                scope.AcquireTransition();
            }
            else
            {
                scope.Retain(1);
            }

            return true;
        }
        catch (GraphBudgetExceededException error) when (error.Budget == dimension)
        {
            return false;
        }
    }

    /// <summary>Provides deterministic monotonic units without reading a domain clock or sleeping.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly long _frequency;
        private int _frequencyReads;
        private long _timestamp;
        private int _timestampReads;

        internal ManualTimeProvider(
            long frequency = TimeSpan.TicksPerSecond,
            long timestamp = 0
        )
        {
            _frequency = frequency;
            _timestamp = timestamp;
        }

        internal int FrequencyReads => Volatile.Read(ref _frequencyReads);

        internal int TimestampReads => Volatile.Read(ref _timestampReads);

        public override long TimestampFrequency
        {
            get
            {
                Interlocked.Increment(ref _frequencyReads);

                return _frequency;
            }
        }

        public override long GetTimestamp()
        {
            Interlocked.Increment(ref _timestampReads);

            return Volatile.Read(ref _timestamp);
        }

        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException(
            "Execution timing must not read a domain clock.");

        internal void Advance(
            long units
        ) => Interlocked.Add(ref _timestamp, units);

        internal void SetTimestamp(
            long timestamp
        ) => Interlocked.Exchange(ref _timestamp, timestamp);
    }

    /// <summary>Makes any unnecessary clock interaction fail deterministically.</summary>
    private sealed class ForbiddenTimeProvider : TimeProvider
    {
        public override long TimestampFrequency => throw new InvalidOperationException("No clock was requested.");

        public override long GetTimestamp() => throw new InvalidOperationException("No clock was requested.");
    }
}
