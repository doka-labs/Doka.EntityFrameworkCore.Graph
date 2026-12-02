namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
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
}
