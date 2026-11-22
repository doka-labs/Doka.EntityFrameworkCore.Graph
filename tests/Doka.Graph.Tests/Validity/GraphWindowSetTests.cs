namespace Doka.Graph.Tests;

/// <summary>Checks interval algebra against direct time-membership oracles and explicit boundary cases.</summary>
public sealed class GraphWindowSetTests
{
    private static readonly DateTime s_originUtc = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphTimeWindow[] s_inputWindows = CreateInputWindows();

    /// <summary>Gets every pair of valid small windows, including either unbounded side.</summary>
    public static TheoryData<int, int> RawWindowPairs { get; } = CreateRawWindowPairs();

    /// <summary>Gets every pair of four-tick availability masks.</summary>
    public static TheoryData<int, int> MaskPairs { get; } = CreateMaskPairs();

    /// <summary>Gets every ordered departure/arrival pair for every four-tick availability mask.</summary>
    public static TheoryData<int, int, int> CoverageCases { get; } = CreateCoverageCases();

    [Fact]
    public void Create_EmptyInput_HasNoAvailableInstant()
    {
        // Arrange
        var instant = s_originUtc;

        // Act
        var result = GraphWindowSet.Create([]);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
        Assert.Empty(result.Windows.ToArray());
        Assert.False(result.Contains(instant));
    }

    [Fact]
    public void Create_OverlappingAndTouchingInputs_BecomeOneMaximalWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(4, 8), Window(0, 3), Window(2, 4), Window(0, 3)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(Window(0, 8), result[0]);
    }

    [Fact]
    public void Create_PositiveGap_RemainsUnavailable()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(4, 6), Window(0, 3)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal(Window(0, 3), result[0]);
        Assert.Equal(Window(4, 6), result[1]);
        Assert.False(result.Contains(At(3)));
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Create_Canonicalization_PreservesIndependentRawWindowMembership(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        GraphTimeWindow[] input = [s_inputWindows[firstIndex], s_inputWindows[secondIndex]];
        var expected = RawMembership(input);

        // Act
        var result = GraphWindowSet.Create(input);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Union_Union_MatchesIndependentBooleanUnion(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask | secondMask);

        // Act
        var result = first.Union(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Intersect_Intersection_MatchesIndependentBooleanIntersection(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask & secondMask);

        // Act
        var result = first.Intersect(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Except_Withdrawal_MatchesIndependentBooleanDifference(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask & ~secondMask);

        // Act
        var result = first.Except(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Union_UnionWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 0);

        // Act
        var result = first.Union(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Intersect_IntersectionWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 1);

        // Act
        var result = first.Intersect(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Except_WithdrawalWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 2);

        // Act
        var result = first.Except(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Fact]
    public void Except_WithdrawingMiddleCoverage_SplitsTheWindow()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 10)]);
        var withdrawal = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(new[] { Window(0, 3), Window(7, 10) }, result.Windows.ToArray());
        Assert.Equal(Window(0, 10), original[0]);
    }

    [Fact]
    public void Except_OneWithdrawal_MaySpanSeveralOriginalWindows()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6), Window(8, 10)]);
        var withdrawal = GraphWindowSet.Create([Window(1, 9)]);

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(new[] { Window(0, 1), Window(9, 10) }, result.Windows.ToArray());
    }

    [Fact]
    public void Except_MultipleWithdrawals_PreserveBothInfiniteSidesAcrossAnOriginalGap()
    {
        // Arrange
        var original = GraphWindowSet.Create([new GraphTimeWindow(null, At(2)), new GraphTimeWindow(At(4), null)]);
        var withdrawal = GraphWindowSet.Create([Window(1, 5), Window(7, 9)]);
        GraphTimeWindow[] expected = [new(null, At(1)), Window(5, 7), new(At(9), null)];

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(expected, result.Windows.ToArray());
        AssertCanonical(result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Union_BinaryOperations_PreserveBothInputSetsAndTheirMembership(
        int operation
    )
    {
        // Arrange
        var first = GraphWindowSet.Create([new GraphTimeWindow(null, At(2)), Window(4, 8)]);
        var second = GraphWindowSet.Create([Window(-1, 5), new GraphTimeWindow(At(7), null)]);
        var firstWindows = first.Windows.ToArray();
        var secondWindows = second.Windows.ToArray();
        var firstMembership = ObserveMembership(first);
        var secondMembership = ObserveMembership(second);

        // Act
        var result = operation switch
        {
            0 => first.Union(second),
            1 => first.Intersect(second),
            _ => first.Except(second),
        };

        // Assert
        Assert.NotNull(result);
        Assert.Equal(firstWindows, first.Windows.ToArray());
        Assert.Equal(secondWindows, second.Windows.ToArray());
        Assert.Equal(firstMembership, ObserveMembership(first));
        Assert.Equal(secondMembership, ObserveMembership(second));
    }

    [Fact]
    public void Except_RemovingTheWholeTimeSet_ProducesEmptyAvailability()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6)]);

        // Act
        var result = original.Except(GraphWindowSet.Unbounded);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
        Assert.Equal(2, original.Count);
    }

    [Fact]
    public void Except_WithdrawingItself_ProducesEmptyAvailability()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6)]);

        // Act
        var result = original.Except(original);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
    }

    [Fact]
    public void Intersect_ContactWithoutOverlap_HasAnEmptyIntersection()
    {
        // Arrange
        var first = GraphWindowSet.Create([Window(0, 3)]);
        var second = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = first.Intersect(second);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
    }

    [Fact]
    public void Except_ExactWithdrawal_DoesNotRemoveBoundaryNeighbors()
    {
        // Arrange
        var first = GraphWindowSet.Create([Window(0, 3), Window(7, 10)]);
        var second = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = first.Except(second);

        // Assert
        Assert.Equal(first.Windows.ToArray(), result.Windows.ToArray());
    }

    [Fact]
    public void Create_UnboundedSides_CanMeetAtOneInstant()
    {
        // Arrange
        GraphTimeWindow[] input = [new(null, At(0)), new(At(0), null)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Same(GraphWindowSet.Unbounded, result);
    }

    [Fact]
    public void Except_WithdrawingFiniteWindowFromUnbounded_KeepsBothInfiniteSides()
    {
        // Arrange
        var withdrawal = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(withdrawal);

        // Assert
        Assert.Equal(
            new[] { new GraphTimeWindow(null, At(0)), new GraphTimeWindow(At(3), null) },
            result.Windows.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Except_WithdrawingAnInfiniteSide_KeepsTheOppositeSide(
        bool lower
    )
    {
        // Arrange
        var removed = lower
            ? new GraphTimeWindow(null, At(0))
            : new GraphTimeWindow(At(0), null);

        var expected = lower
            ? new GraphTimeWindow(At(0), null)
            : new GraphTimeWindow(null, At(0));

        var withdrawal = GraphWindowSet.Create([removed]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(withdrawal);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(expected, result[0]);
    }

    [Theory]
    [InlineData(-3, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Contains_Membership_UsesAnInclusiveStartAndExclusiveEnd(
        int tick,
        bool expected
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var actual = set.Contains(At(tick));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [MemberData(nameof(CoverageCases))]
    public void Covers_ContinuousCoverage_MatchesIndependentTickEnumeration(
        int mask,
        int departure,
        int arrival
    )
    {
        // Arrange
        var set = FromMask(mask);
        var expected = ExpectedCoverage(mask, departure, arrival);

        // Act
        var actual = set.Covers(At(departure), At(arrival));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(0, 4, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 3, false)]
    [InlineData(3, 4, false)]
    public void Covers_Coverage_StillRequiresDepartureWhenDurationIsZero(
        int departure,
        int arrival,
        bool expected
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var actual = set.Covers(At(departure), At(arrival));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Covers_TouchingWindows_ProvideContinuousTraversalCoverage()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3), Window(3, 6)]);

        // Act
        var actual = set.Covers(At(0), At(6));

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Covers_WindowGap_PreventsContinuousTraversalCoverage()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3), Window(4, 6)]);

        // Act
        var actual = set.Covers(At(0), At(6));

        // Assert
        Assert.False(actual);
    }

    [Fact]
    public void Covers_ReversedTraversalBounds_AreRejected()
    {
        // Arrange
        var set = GraphWindowSet.Unbounded;

        // Act
        var error = Record.Exception(() => set.Covers(At(2), At(1)));

        // Assert
        var typed = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("arrivalUtc", typed.ParamName);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Contains_Membership_DoesNotReinterpretAnUnconvertedInput(
        DateTimeKind kind
    )
    {
        // Arrange
        var input = new DateTime(s_originUtc.Ticks, kind);

        // Act
        var error = Record.Exception(() => GraphWindowSet.Unbounded.Contains(input));

        // Assert
        var typed = Assert.IsType<ArgumentException>(error);
        Assert.Equal("utc", typed.ParamName);
    }

    [Theory]
    [InlineData(true, DateTimeKind.Local)]
    [InlineData(true, DateTimeKind.Unspecified)]
    [InlineData(false, DateTimeKind.Local)]
    [InlineData(false, DateTimeKind.Unspecified)]
    public void Covers_Coverage_DoesNotReinterpretUnconvertedBounds(
        bool departure,
        DateTimeKind kind
    )
    {
        // Arrange
        var input = new DateTime(s_originUtc.Ticks, kind);
        var first = departure
            ? input
            : s_originUtc;

        var last = departure
            ? s_originUtc
            : input;

        // Act
        var error = Record.Exception(() => GraphWindowSet.Unbounded.Covers(first, last));

        // Assert
        var typed = Assert.IsType<ArgumentException>(error);
        Assert.Equal(
            departure
                ? "departureUtc"
                : "arrivalUtc",
            typed.ParamName);
    }

    [Fact]
    public void Contains_UpperInfinity_IncludesTheLargestRepresentableInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(At(0), null)]);

        // Act
        var actual = set.Contains(maximum);

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Contains_AFiniteMaximum_EndStillExcludesThatInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(null, maximum)]);

        // Act
        var actual = set.Contains(maximum);

        // Assert
        Assert.False(actual);
    }

    [Fact]
    public void Covers_UnboundedTraversal_CanArriveAtTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);

        // Act
        var actual = GraphWindowSet.Unbounded.Covers(maximum, maximum);

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Covers_Finite_EndPermitsArrivalAtTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(At(0), maximum)]);

        // Act
        var actual = set.Covers(At(0), maximum);

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Create_LowerInfinityBeforeMinimum_IsNotReplacedWithAMinimumSentinel()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var window = new GraphTimeWindow(null, minimum);

        // Act
        var set = GraphWindowSet.Create([window]);

        // Assert
        Assert.Equal(1, set.Count);
        Assert.Equal(window, set[0]);
        Assert.False(set.Contains(minimum));
    }

    [Fact]
    public void Except_RemovingAllRepresentableInstants_KeepsTheFormalLowerInfiniteWindow()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var removed = GraphWindowSet.Create([new GraphTimeWindow(minimum, null)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(removed);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(null, minimum), result[0]);
    }

    [Fact]
    public void Intersect_Intersection_PreservesTheFormalWindowBeforeMinimum()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var original = GraphWindowSet.Create([new GraphTimeWindow(null, minimum)]);
        var other = GraphWindowSet.Create([new GraphTimeWindow(null, At(0))]);

        // Act
        var result = original.Intersect(other);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(null, minimum), result[0]);
    }

    [Fact]
    public void Except_RemovingFiniteMaximumCoverage_KeepsTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var removed = GraphWindowSet.Create([new GraphTimeWindow(null, maximum)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(removed);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(maximum, null), result[0]);
        Assert.True(result.Contains(maximum));
    }

    [Fact]
    public void Create_CallerBufferMutation_CannotChangeTheOwnedSet()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 3), Window(5, 8)];
        var expected = (GraphTimeWindow[])input.Clone();

        // Act
        var set = GraphWindowSet.Create(input);
        Array.Fill(input, new GraphTimeWindow(null, null));

        // Assert
        Assert.Equal(expected, set.Windows.ToArray());
        Assert.False(set.Contains(At(4)));
    }

    [Fact]
    public void Create_LargeRedundantInput_RetainsOnlyItsCanonicalWindow()
    {
        // Arrange
        var input = new GraphTimeWindow[2048];
        Array.Fill(input, Window(0, 8));

        // Act
        var set = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(1, set.Count);
        Assert.Equal(1, set.Windows.Length);
        Assert.Equal(Window(0, 8), set[0]);
    }

    [Fact]
    public void Contains_StoredMicroseconds_DoNotRoundMembershipInstants()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(1, 21)], GraphTimePolicy.Microseconds);

        // Act
        var available = set.Contains(At(19));
        var expired = set.Contains(At(20));

        // Assert
        Assert.Equal(Window(0, 20), set[0]);
        Assert.True(available);
        Assert.False(expired);
    }

    [Fact]
    public void Create_AValidNeighbor_CannotRepairAnEmptyRawWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 100), Window(3, 3)];

        // Act
        var error = Record.Exception(() => GraphWindowSet.Create(input));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.EmptyWindow,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }

    [Fact]
    public void Create_AValidNeighbor_CannotRepairAPrecisionCollapsedWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 100), Window(2, 8)];

        // Act
        var error = Record.Exception(() => GraphWindowSet.Create(input, GraphTimePolicy.Microseconds));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.CollapsedWindow,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Union_NullSetOperand_IsRejected(
        int operation
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        // WHY: Deliberately violate nullable annotations to verify the public runtime boundary.
        var error = Record.Exception(() => operation switch
        {
            0 => set.Union(null!),
            1 => set.Intersect(null!),
            _ => set.Except(null!),
        });

        // Assert
        var typed = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("other", typed.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void GraphWindowSet_Indexer_RejectsAnOutOfRangeIndex(
        int index
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var error = Record.Exception(() => set[index]);

        // Assert
        Assert.IsType<IndexOutOfRangeException>(error);
    }

    /// <summary>Builds valid raw intervals independently of canonicalization.</summary>
    private static GraphTimeWindow[] CreateInputWindows()
    {
        var result = new List<GraphTimeWindow> { new(null, null) };

        for (var tick = -2; tick <= 2; tick++)
        {
            result.Add(new GraphTimeWindow(null, At(tick)));
            result.Add(new GraphTimeWindow(At(tick), null));
        }

        for (var start = -2; start < 2; start++)
        {
            for (var end = start + 1; end <= 2; end++)
            {
                result.Add(Window(start, end));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    /// <summary>Exposes individually discoverable primitive theory arguments.</summary>
    private static TheoryData<int, int> CreateRawWindowPairs()
    {
        var result = new TheoryData<int, int>();

        for (var first = 0; first < s_inputWindows.Length; first++)
        {
            for (var second = 0; second < s_inputWindows.Length; second++)
            {
                result.Add(first, second);
            }
        }

        return result;
    }

    /// <summary>Enumerates all pairs of independent four-bit time-membership sets.</summary>
    private static TheoryData<int, int> CreateMaskPairs()
    {
        var result = new TheoryData<int, int>();

        for (var first = 0; first < 16; first++)
        {
            for (var second = 0; second < 16; second++)
            {
                result.Add(first, second);
            }
        }

        return result;
    }

    /// <summary>Enumerates bounded departure/arrival pairs without depending on interval algorithms.</summary>
    private static TheoryData<int, int, int> CreateCoverageCases()
    {
        var result = new TheoryData<int, int, int>();

        for (var mask = 0; mask < 16; mask++)
        {
            for (var departure = -1; departure <= 4; departure++)
            {
                for (var arrival = departure; arrival <= 5; arrival++)
                {
                    result.Add(mask, departure, arrival);
                }
            }
        }

        return result;
    }

    /// <summary>Produces source unit windows from an independent bit-set fixture.</summary>
    private static GraphWindowSet FromMask(
        int mask
    )
    {
        var input = new List<GraphTimeWindow>();

        for (var tick = 0; tick < 4; tick++)
        {
            if ((mask & (1 << tick)) is not 0)
            {
                input.Add(Window(tick, tick + 1));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return GraphWindowSet.Create(input.ToArray());
    }

    /// <summary>Evaluates raw-window membership directly, without sorting, merging or set operations.</summary>
    private static bool[] RawMembership(
        ReadOnlySpan<GraphTimeWindow> input
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var instant = At(offset - 3);

            foreach (var window in input)
            {
                if (RawContains(window, instant))
                {
                    result[offset] = true;
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>Applies Boolean operations directly to the raw interval membership predicates.</summary>
    private static bool[] RawBinaryMembership(
        GraphTimeWindow first,
        GraphTimeWindow second,
        int operation
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var instant = At(offset - 3);
            var left = RawContains(first, instant);
            var right = RawContains(second, instant);
            result[offset] = operation switch
            {
                0 => left || right,
                1 => left && right,
                _ => left && !right,
            };
        }

        return result;
    }

    /// <summary>States half-open membership independently of canonical ordering or production helpers.</summary>
    private static bool RawContains(
        GraphTimeWindow window,
        DateTime instant
    ) => (window.Start is null || window.Start <= instant)
        && (window.End is null || instant < window.End);

    /// <summary>Evaluates the expected membership directly from a bit mask.</summary>
    private static bool[] MaskMembership(
        int mask
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            var tick = offset - 3;
            result[offset] = tick is >= 0 and < 4 && (mask & (1 << tick)) is not 0;
        }

        return result;
    }

    /// <summary>Reads precisely the oracle's bounded observation domain from an actual result.</summary>
    private static bool[] ObserveMembership(
        GraphWindowSet set
    )
    {
        var result = new bool[8];

        for (var offset = 0; offset < result.Length; offset++)
        {
            result[offset] = set.Contains(At(offset - 3));
        }

        return result;
    }

    /// <summary>Independently enumerates admitted departure and every required discrete tick.</summary>
    private static bool ExpectedCoverage(
        int mask,
        int departure,
        int arrival
    )
    {
        if (departure < 0
            || departure >= 4
            || (mask & (1 << departure)) is 0)
        {
            return false;
        }

        for (var tick = departure; tick < arrival; tick++)
        {
            if (tick >= 4
                || (mask & (1 << tick)) is 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks observable canonical representation in addition to time-membership equivalence.</summary>
    private static void AssertCanonical(
        GraphWindowSet set
    )
    {
        for (var index = 0; index < set.Count; index++)
        {
            var window = set[index];
            Assert.True(window.Start is null || window.Start.Value.Kind is DateTimeKind.Utc);
            Assert.True(window.End is null || window.End.Value.Kind is DateTimeKind.Utc);
            Assert.True(window.Start is null || window.End is null || window.Start < window.End);

            if (index > 0)
            {
                Assert.True(
                    set[index - 1].End is { } previousEnd
                    && window.Start is { } nextStart
                    && previousEnd < nextStart);
            }
        }
    }

    /// <summary>Creates finite fixture windows on the exact test tick axis.</summary>
    private static GraphTimeWindow Window(
        int start,
        int end
    ) => new(At(start), At(end));

    /// <summary>Maps a small relative tick to a fixed UTC instant without using the system clock.</summary>
    private static DateTime At(
        int tick
    ) => s_originUtc.AddTicks(tick);
}
