namespace Doka.Graph.Tests;

/// <summary>Qualifies spatial searches against independent reference calculations and adversarial inputs.</summary>
public sealed class GraphKdIndexTests
{
    private static readonly IComparer<NodeReference<int, int>> s_order =
        Comparer<NodeReference<int, int>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private static readonly IEqualityComparer<NodeReference<int, int>> s_equality =
        EqualityComparer<NodeReference<int, int>>.Default;

    /// <summary>Single-node inspection borrows captured memory without materializing a tree-sized result.</summary>
    [Fact]
    public void InspectNode_SingleNodeInspection_DoesNotRetainAWholeInspectionCollection()
    {
        // Arrange
        var index = Create(1, [Point(1, 1d), Point(2, 2d), Point(3, 3d)]);
        var expected = index
            .Inspect(CancellationToken.None)[1];

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 0,
                MaxExaminedTransitions = 1,
            },
            CancellationToken.None);

        // Act
        var actual = index.InspectNode(1, execution);

        // Assert
        Assert.Equal(expected.Ordinal, actual.Ordinal);
        Assert.Equal(expected.Node, actual.Node);
        Assert.Equal(expected.Axis, actual.Axis);
        Assert.Equal(expected.Left, actual.Left);
        Assert.Equal(expected.Right, actual.Right);
        Assert.Equal(expected.Coordinates, actual.Coordinates);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Rejects an invalid ordinal before touching the private compact node array.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void InspectNode_SingleNodeInspection_RejectsMissingOrdinals(
        int ordinal
    )
    {
        // Arrange
        var index = Create(1, [Point(1, 1d)]);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var failure = Record.Exception(() => index.InspectNode(ordinal, execution));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(failure);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(17)]
    [InlineData(31)]
    [InlineData(71)]
    [InlineData(121)]
    [InlineData(217)]
    public void Nearest_WideBinaryExponentSearch_MatchesIndependentIntegerConstructionOracle(
        int seed
    )
    {
        // Arrange
        const int dimensions = 3;
        const int count = 93;
        var random = new Random(seed);
        var points = new GraphKdPoint<int, int>[count];
        var expectedSquares = new BigInteger[count];
        double[] origin = [Math.ScaleB(3d, -400), Math.ScaleB(-5d, 700), Math.ScaleB(7d, -900)];
        BigInteger[] originUnits = [(BigInteger)3 << 674, (BigInteger)(-5) << 1774, (BigInteger)7 << 174];
        var radius = Math.ScaleB(1d, 900);
        var radiusUnits = BigInteger.One << 1974;

        // WHY: Construct exact integer units independently alongside dyadic inputs; do not decode production doubles.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var point = 0; point < count; point++)
        {
            var coordinates = new double[dimensions];

            // WHY: Each axis has an independently constructed exact binary value and oracle contribution.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var axis = 0; axis < dimensions; axis++)
            {
                var coefficient = random.Next(-15, 16);
                var exponent = random.Next(-1000, 1001);
                coordinates[axis] = Math.ScaleB(coefficient, exponent);
                var units = (BigInteger)coefficient << (exponent + 1074);
                var difference = units - originUnits[axis];
                expectedSquares[point] += difference * difference;
            }

            points[point] = Point(point + 1, coordinates);
        }

        var index = Create(dimensions, points);
        var expected = Enumerable
            .Range(0, count)
            .OrderBy(point => expectedSquares[point])
            .ThenBy(point => point)
            .Take(11)
            .Select(point => point + 1)
            .ToArray();

        var expectedRadius = Enumerable
            .Range(0, count)
            .Where(point => expectedSquares[point] <= radiusUnits * radiusUnits)
            .OrderBy(point => expectedSquares[point])
            .ThenBy(point => point)
            .Select(point => point + 1)
            .ToArray();

        // Act
        var matches = index.Nearest(origin, 11, CancellationToken.None);
        var streamed = index
            .EnumerateRadius(origin, radius, new GraphQueryOptions(), CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        // Assert
        Assert.Equal(expected, matches.Select(match => match.Node.Key));
        Assert.Equal(expectedRadius, streamed);
    }

    [Fact]
    public void Nearest_SharedExecution_RetainsItsWorkAndReleasesQueryScratch()
    {
        // Arrange
        var index = Create(1, [Point(1, 1), Point(2, 2), Point(3, 3)]);
        var scope = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 100,
                MaxRetainedSearchStates = 10,
            },
            CancellationToken.None);

        scope.AcquireTransition();

        // Act
        var matches = index.Nearest([0], 2, scope);

        // Assert
        Assert.Equal(2, matches.Count);
        Assert.True(scope.ExaminedTransitions > 1);
        Assert.Equal(0, scope.RetainedRecords);
    }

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

    [Fact]
    public void Constructor_ConstructionBudgetFailure_IsNotWrappedBySorting()
    {
        // Arrange
        var points = Generate(1, 31);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 32 };

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            s_order,
            s_equality,
            options,
            CancellationToken.None));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
    }

    [Fact]
    public void EnumerateRadius_StreamingComparerFailure_PreservesOriginalExceptionAndReleasesRetainedStates()
    {
        // Arrange
        var fail = false;
        var original = new InvalidOperationException("Comparer probe.");

        // WHY: The failure flag deliberately changes after construction to probe the streaming comparer path.
        // ReSharper disable once AccessToModifiedClosure
        var order = Comparer<NodeReference<int, int>>.Create((left, right) => fail
            ? throw original
            : left.Key.CompareTo(right.Key));

        var index = new GraphKdIndex<int, int>(
            1,
            [Point(1, 0), Point(2, 0), Point(3, 0)],
            order,
            s_equality,
            CancellationToken.None);

        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 30 },
            CancellationToken.None);

        fail = true;

        // Act
        var failure = Record.Exception(() => index
            .EnumerateRadius(new double[] { 0 }, 1, scope)
            .ToArray());

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void Constructor_Construction_ObservesCancellationTriggeredDuringNodeComparison()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();

        // WHY: Construction invokes this comparer synchronously while the cancellation source is still owned.
        // ReSharper disable once AccessToDisposedClosure
        var order = Comparer<NodeReference<int, int>>.Create((left, right) =>
        {
            cancellation.Cancel();

            return left.Key.CompareTo(right.Key);
        });

        var points = Generate(1, 31);
        var cancellationToken = cancellation.Token;

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            order,
            s_equality,
            cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
    }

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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void Select_Searches_MatchIndependentIntegerDistanceReference(
        int dimensions
    )
    {
        // Arrange
        var points = Generate(dimensions, 121);
        var index = Create(dimensions, points);
        var origin = new double[dimensions];
        var lower = new double[dimensions];
        var upper = new double[dimensions];
        Array.Fill(lower, -3d);
        Array.Fill(upper, 5d);
        var expectedNearest = points
            .OrderBy(point => IntegerDistance(point.Coordinates.Span))
            .ThenBy(point => point.Node.Key)
            .Take(13)
            .Select(point => point.Node.Key)
            .ToArray();

        var expectedRadius = points
            .Where(point => IntegerDistance(point.Coordinates.Span) <= 81)
            .OrderBy(point => IntegerDistance(point.Coordinates.Span))
            .ThenBy(point => point.Node.Key)
            .Select(point => point.Node.Key)
            .ToArray();

        var expectedRange = points
            .Where(point => InBox(point.Coordinates.Span, lower, upper))
            .OrderBy(point => point.Node.Key)
            .Select(point => point.Node.Key)
            .ToArray();

        // Act
        var nearest = index
            .Nearest(origin, 13, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var radius = index
            .WithinRadius(origin, 9, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var range = index
            .WithinRange(lower, upper, CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var streamedRadius = index
            .EnumerateRadius(origin, 9, new GraphQueryOptions(), CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        var streamedRange = index
            .EnumerateRange(lower, upper, new GraphQueryOptions(), CancellationToken.None)
            .Select(match => match.Node.Key)
            .ToArray();

        // Assert
        Assert.Equal(expectedNearest, nearest);
        Assert.Equal(expectedRadius, radius);
        Assert.Equal(expectedRange, range);
        Assert.Equal(expectedRadius, streamedRadius);
        Assert.Equal(expectedRange, streamedRange);
    }

    [Fact]
    public void Nearest_Equal_CoordinatesRetainEveryIdentityAndResolveTiesByNodeOrder()
    {
        // Arrange
        GraphKdPoint<int, int>[] points = [Point(9, 1, 2), Point(3, 1, 2), Point(5, 1, 2)];
        var index = Create(2, points);
        int[] expectedNearest = [3, 5];
        int[] expectedAll = [3, 5, 9];

        // Act
        var nearest = index.Nearest([1, 2], 2, CancellationToken.None);
        var radius = index.WithinRadius([1, 2], 0, CancellationToken.None);
        var range = index.WithinRange([1, 2], [1, 2], CancellationToken.None);

        // Assert
        Assert.Equal(expectedNearest, nearest.Select(match => match.Node.Key));
        Assert.Equal(expectedAll, radius.Select(match => match.Node.Key));
        Assert.Equal(expectedAll, range.Select(match => match.Node.Key));
        Assert.All(nearest, match => Assert.Equal(0d, match.Distance));
        Assert.All(range, match => Assert.Null(match.Distance));
    }

    [Fact]
    public void Nearest_SquaredDistanceUnderflow_DoesNotTurnDistinctDistancesIntoTies()
    {
        // Arrange
        var index = Create(1, [Point(1, 2e-300), Point(2, 1e-300)]);
        int[] expected = [2, 1];

        // Act
        var matches = index.Nearest([0], 2, CancellationToken.None);
        var radius = index.WithinRadius([0], 1e-300, CancellationToken.None);

        // Assert
        Assert.Equal(expected, matches.Select(match => match.Node.Key));
        Assert.Equal(1e-300, matches[0].Distance);
        Assert.Equal(
            2,
            Assert.Single(radius)
                .Node.Key);
    }

    [Fact]
    public void Nearest_SquaredDistanceOverflow_DoesNotTurnDistinctDistancesIntoTies()
    {
        // Arrange
        var index = Create(2, [Point(1, double.MaxValue, double.MaxValue), Point(2, double.MaxValue, 0)]);
        int[] expected = [2, 1];

        // Act
        var matches = index.Nearest([0, 0], 2, CancellationToken.None);
        var radius = index.WithinRadius([0, 0], double.MaxValue, CancellationToken.None);

        // Assert
        Assert.Equal(expected, matches.Select(match => match.Node.Key));
        Assert.Equal(double.MaxValue, matches[0].Distance);
        Assert.Equal(double.PositiveInfinity, matches[1].Distance);
        Assert.Equal(
            2,
            Assert.Single(radius)
                .Node.Key);
    }

    [Fact]
    public void Nearest_SubtractionOverflow_StillPreservesExactDistanceOrder()
    {
        // Arrange
        var index = Create(1, [Point(1, double.MaxValue), Point(2, double.MaxValue / 2)]);
        int[] expected = [2, 1];

        // Act
        var matches = index.Nearest([-double.MaxValue], 2, CancellationToken.None);

        // Assert
        Assert.Equal(expected, matches.Select(match => match.Node.Key));
        Assert.All(matches, match => Assert.Equal(double.PositiveInfinity, match.Distance));
    }

    [Fact]
    public void Nearest_Rounded_EqualSumsStillRespectTheSmallerExactBinaryDistance()
    {
        // Arrange
        var index = Create(2, [Point(1, 1, Math.ScaleB(1, -30)), Point(2, 1, 0)]);

        // Act
        var nearest = index.Nearest([0, 0], CancellationToken.None);
        var radius = index.WithinRadius([0, 0], 1, CancellationToken.None);

        // Assert
        Assert.Equal(2, nearest?.Node.Key);
        Assert.Equal(
            2,
            Assert.Single(radius)
                .Node.Key);
    }

    [Fact]
    public void WithinRadius_MinimumSubnormalRadius_IsInclusiveAndDoesNotAdmitTwiceTheRadius()
    {
        // Arrange
        var index = Create(1, [Point(1, double.Epsilon * 2), Point(2, double.Epsilon)]);

        // Act
        var matches = index.WithinRadius([0], double.Epsilon, CancellationToken.None);

        // Assert
        Assert.Equal(
            2,
            Assert.Single(matches)
                .Node.Key);

        Assert.Equal(double.Epsilon, matches[0].Distance);
    }

    [Fact]
    public void Clear_Index_CapturesSourceCoordinatesAndCollection()
    {
        // Arrange
        double[] coordinates = [1, 2];
        var point = new GraphKdPoint<int, int>(Reference(1), coordinates);
        var points = new List<GraphKdPoint<int, int>> { point };
        var index = Create(2, points);

        // Act
        coordinates[0] = 999;
        points.Clear();
        var nearest = index.Nearest([1, 2], CancellationToken.None);

        // Assert
        Assert.Equal(1, index.Count);
        Assert.Equal(0d, nearest?.Distance);
        Assert.Equal(new double[] { 1, 2 }, nearest?.Coordinates.ToArray());
    }

    [Fact]
    public void Inspect_Inspection_IsBalancedAndPreservesEveryPointExactlyOnce()
    {
        // Arrange
        var index = Create(3, Generate(3, 257));

        // Act
        var nodes = index.Inspect(CancellationToken.None);
        var height = Height(nodes, index.RootOrdinal);

        // Assert
        Assert.Equal(257, nodes.Count);
        Assert.Equal(
            257,
            nodes
                .Select(node => node.Node.Key)
                .Distinct()
                .Count());

        Assert.InRange(height, 1, 9);
        Assert.All(nodes, node => Assert.InRange(node.Axis, 0, 2));
        Assert.Equal(Enumerable.Range(0, nodes.Count), nodes.Select(node => node.Ordinal));
    }

    [Fact]
    public void Nearest_Nearest_PrunesAnOrderedOneDimensionalDataSet()
    {
        // Arrange
        var points = Enumerable
            .Range(0, 4095)
            .Select(value => Point(value + 1, value))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };
        int[] expected = [1, 2, 3];

        // Act
        var matches = index.Nearest([0.125], 3, options, CancellationToken.None);

        // Assert
        Assert.Equal(expected, matches.Select(match => match.Node.Key));
    }

    [Fact]
    public void Nearest_ZeroDistanceAtFirstNodeRank_CompletesWithoutScanningEveryCoincidentPoint()
    {
        // Arrange
        var points = Enumerable
            .Range(1, 4095)
            .Select(value => Point(value, 0))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };

        // Act
        var match = index.Nearest([0], options, CancellationToken.None);

        // Assert
        Assert.Equal(1, match?.Node.Key);
        Assert.Equal(0d, match?.Distance);
    }

    [Fact]
    public void First_RadiusStream_CanYieldBeforeInspectingEveryMatch()
    {
        // Arrange
        var points = Enumerable
            .Range(0, 4095)
            .Select(value => Point(value + 1, value))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };

        // Act
        var match = index
            .EnumerateRadius(new double[] { 0 }, 10000, options, CancellationToken.None)
            .First();

        // Assert
        Assert.Equal(1, match.Node.Key);
    }

    [Fact]
    public void First_RangeStream_CanYieldBeforeInspectingEveryMatch()
    {
        // Arrange
        var points = Enumerable
            .Range(0, 4095)
            .Select(value => Point(value + 1, value))
            .ToArray();

        var index = Create(1, points);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 80 };

        // Act
        var match = index
            .EnumerateRange(new double[] { 0 }, new double[] { 10000 }, options, CancellationToken.None)
            .First();

        // Assert
        Assert.Equal(1, match.Node.Key);
    }

    [Fact]
    public void Nearest_CancelledSearch_DoesNotMutateTheCapturedIndex()
    {
        // Arrange
        var index = Create(1, [Point(1, 1)]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act
        var cancellationToken = cancellation.Token;
        var failure = Record.Exception(() => index.Nearest([0], cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(1, index.Count);
    }

    [Fact]
    public void Nearest_EmptyIndexesAndZeroRequestedNeighbors_ReturnEmptyResults()
    {
        // Arrange
        var empty = Create(1, []);
        var populated = Create(1, [Point(1, 1)]);

        // Act
        var absent = empty.Nearest([0], CancellationToken.None);
        var noRequested = populated.Nearest([0], 0, CancellationToken.None);
        var noRadius = empty.WithinRadius([0], 1, CancellationToken.None);
        var noRange = empty.WithinRange([0], [1], CancellationToken.None);

        // Assert
        Assert.Null(absent);
        Assert.Empty(noRequested);
        Assert.Empty(noRadius);
        Assert.Empty(noRange);
        Assert.Null(empty.RootOrdinal);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity)]
    public void Constructor_NonfinitePoint_CoordinatesAreRejected(
        double coordinate
    )
    {
        // Arrange
        var reference = Reference(1);

        // Act
        var failure = Record.Exception(() => new GraphKdPoint<int, int>(reference, [coordinate]));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public void Create_DuplicateNodeIdentity_IsRejected()
    {
        // Arrange
        GraphKdPoint<int, int>[] points = [Point(1, 1), Point(1, 2)];

        // Act
        var failure = Record.Exception(() => Create(1, points));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Fact]
    public void Constructor_NonuniqueNodeTieOrder_IsRejected()
    {
        // Arrange
        GraphKdPoint<int, int>[] points = [Point(1, 1), Point(2, 2)];
        var order = Comparer<NodeReference<int, int>>.Create(static (_, _) => 0);

        // Act
        var failure = Record.Exception(() => new GraphKdIndex<int, int>(
            1,
            points,
            order,
            s_equality,
            CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Theory]
    [InlineData("count")]
    [InlineData("dimensions")]
    [InlineData("radius")]
    [InlineData("boundaries")]
    public void Nearest_InvalidSearchArguments_AreRejected(
        string argument
    )
    {
        // Arrange
        var index = Create(1, [Point(1, 1)]);

        // Act
        var failure = Record.Exception(() =>
        {
            switch (argument)
            {
                case "count":
                    index.Nearest([0], -1, CancellationToken.None);
                    break;
                case "dimensions":
                    index.Nearest([0, 0], CancellationToken.None);
                    break;
                case "radius":
                    index.WithinRadius([0], -1, CancellationToken.None);
                    break;
                case "boundaries":
                    index.WithinRange([2], [1], CancellationToken.None);
                    break;
                default:
                    throw new InvalidOperationException("Unknown test argument.");
            }
        });

        // Assert
        Assert.IsType<ArgumentException>(failure, exactMatch: false);
    }

    [Fact]
    public void Nearest_Search_WorkBudgetIsEnforced()
    {
        // Arrange
        var index = Create(1, [Point(1, 1)]);
        var options = new GraphQueryOptions { MaxExaminedTransitions = 0 };

        // Act
        var failure = Record.Exception(() => index.Nearest([0], 1, options, CancellationToken.None));

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphBudgetKind.ExaminedTransitions, budget.Budget);
    }

    private static GraphKdIndex<int, int> Create(
        int dimensions,
        IReadOnlyList<GraphKdPoint<int, int>> points
    ) => new(dimensions, points, s_order, s_equality, CancellationToken.None);

    private static GraphKdPoint<int, int> Point(
        int id,
        params double[] coordinates
    ) => new(Reference(id), coordinates);

    private static NodeReference<int, int> Reference(
        int id
    ) => new(new GraphReference<int>(1), id);

    private static GraphKdPoint<int, int>[] Generate(
        int dimensions,
        int count
    )
    {
        var result = new GraphKdPoint<int, int>[count];
        var random = new Random(93147 + dimensions);

        // WHY: Fixed seeds and integer coordinates provide an independent exact Int64 distance oracle.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < result.Length; index++)
        {
            var coordinates = new double[dimensions];

            // WHY: Coordinate slots are filled in their declared axis order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var axis = 0; axis < coordinates.Length; axis++)
            {
                coordinates[axis] = random.Next(-12, 13);
            }

            result[index] = Point(index + 1, coordinates);
        }

        return result;
    }

    private static long IntegerDistance(
        ReadOnlySpan<double> coordinates
    )
    {
        long distance = 0;

        // WHY: Generated values are small exact integers, so this reference never uses production distance code.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < coordinates.Length; axis++)
        {
            var coordinate = (long)coordinates[axis];
            distance += coordinate * coordinate;
        }

        return distance;
    }

    private static bool InBox(
        ReadOnlySpan<double> point,
        ReadOnlySpan<double> lower,
        ReadOnlySpan<double> upper
    )
    {
        // WHY: This independent predicate evaluates each inclusive boundary without tree traversal.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < point.Length; axis++)
        {
            if (point[axis] < lower[axis]
                || point[axis] > upper[axis])
            {
                return false;
            }
        }

        return true;
    }

    private static int Height(
        IReadOnlyList<GraphKdNode<int, int>> nodes,
        int? ordinal
    ) => ordinal is { } present
        ? 1 + Math.Max(Height(nodes, nodes[present].Left), Height(nodes, nodes[present].Right))
        : 0;
}
