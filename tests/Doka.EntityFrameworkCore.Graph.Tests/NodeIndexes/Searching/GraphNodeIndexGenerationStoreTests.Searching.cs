namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Checks exact distance ties, inclusive boundaries and mapped node order on a real stored tree.</summary>
    [Fact]
    public async Task NearestAsync_PersistentSearch_MatchesIndependentReferenceOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        var root = new GraphNodeIndexStoredNode<long>(
            0,
            10,
            0,
            1,
            2,
            0,
            0,
            [0],
            [],
            10,
            2);

        await fixture.Store.WriteGenerationAsync(
            generation,
            0,
            3,
            Rows(root, Point(1, 2, -1), Point(2, 20, 1)),
            cancellationToken);

        var search = Search(fixture, new GraphNodeIndexStoredGeneration(generation, 0, 3));

        // Act
        var nearest = await search.NearestAsync(new double[] { 0 }, 3, cancellationToken);
        List<long> radius = [];
        await foreach (var match in search
            .RadiusAsync(new double[] { 0 }, 1, cancellationToken)

            // WHY: Factory and enumeration share the same token; the producer honors demand cancellation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            radius.Add(match.Node.Key);
        }

        List<long> range = [];
        await foreach (var match in search
            .RangeAsync(new double[] { -1 }, new double[] { 1 }, cancellationToken)

            // WHY: Factory and enumeration share the same token; the producer honors demand cancellation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            range.Add(match.Node.Key);
        }

        var sqlRange = await fixture
            .Store
            .QueryRange(generation, [-1], [1])
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(
            range,
            sqlRange.Select(row => fixture.Store.CaptureNode(row)
                .Key));

        Assert.Equal(new long[] { 10, 2, 20 }, nearest.Select(match => match.Node.Key));
        Assert.Equal(new long[] { 10, 2, 20 }, radius);
        Assert.Equal(new long[] { 2, 10, 20 }, range);
        Assert.Equal(new double?[] { 0, 1, 1 }, nearest.Select(match => match.Distance));
    }

    /// <summary>Rejects cancelled demands and retired generations instead of reporting empty success.</summary>
    [Fact]
    public async Task NearestAsync_PersistentSearch_RejectsCancellationAndRetirement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(generation, 0, 1, Rows(Point(0, 1, 0)), cancellationToken);
        var search = Search(fixture, new GraphNodeIndexStoredGeneration(generation, 0, 1));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act
        var cancellation =
            await Record.ExceptionAsync(async () => await search.NearestAsync(new double[] { 0 }, 1, cancelled.Token));

        await fixture.Store.RemoveGenerationAsync(generation, cancellationToken);
        var retirement = await Record.ExceptionAsync(async ()
            => await search.NearestAsync(new double[] { 0 }, 1, cancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false);
        Assert.IsType<GraphQueryException>(retirement);
    }

    /// <summary>Compares deterministic balanced-tree searches with a separate exhaustive numeric oracle.</summary>
    [Fact]
    public async Task NearestAsync_PersistentNearest_MatchesExhaustiveQueries()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions { MaxExaminedTransitions = 1000 },
            cancellationToken);

        var generation = Guid.NewGuid();
        var rows = new GraphNodeIndexStoredNode<long>[63];
        BuildBalancedRows(rows, 0, rows.Length);
        await fixture.Store.WriteGenerationAsync(generation, 31, rows.Length, Rows(rows), cancellationToken);
        var search = Search(fixture, new GraphNodeIndexStoredGeneration(generation, 31, rows.Length));
        var origins = new[]
        {
            -100,
            -11.5,
            0,
            9.5,
            100,
        };

        List<long[]> actual = [];
        List<long[]> expected = [];

        // Act
        // WHY: Independent origin queries exercise opposite branches and distance ties in fixed reproducible order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < origins.Length; index++)
        {
            var origin = origins[index];
            var matches = await search.NearestAsync(new[] { origin }, 5, cancellationToken);

            actual.Add(
                matches
                    .Select(match => match.Node.Key)

                    // WHY: Preserve iterator-specific ToArray materialization; spread allocation equivalence is
                    // unproved.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

            expected.Add(ExhaustiveNearest(rows, origin));
        }

        var beforeBox = fixture.Session.Execution.ExaminedTransitions;
        List<long> box = [];
        await foreach (var match in search
            .RangeAsync(new double[] { -31 }, new double[] { -31 }, cancellationToken)

            // WHY: Factory and enumeration share the same token; the producer honors demand cancellation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            box.Add(match.Node.Key);
        }

        var boxWork = fixture.Session.Execution.ExaminedTransitions - beforeBox;
        var sqlBox = await fixture
            .Store
            .QueryRange(generation, [-31], [-31])
            .ToArrayAsync(cancellationToken);

        var sqlBoxKeys = sqlBox
            .Select(row => fixture.Store.CaptureNode(row)
                .Key)
            .ToList();

        // Assert
        Assert.Equal(new long[] { 1 }, box);
        Assert.Equal(box, sqlBoxKeys);

        Assert.True(boxWork < rows.Length);

        // WHY: Each independent query has its own expected sequence; compare in the preserved origin order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < actual.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
        }
    }

    private static long? BuildBalancedRows(
        GraphNodeIndexStoredNode<long>[] rows,
        int start,
        int end
    )
    {
        if (start >= end)
        {
            return null;
        }

        var middle = (start + end) / 2;
        var left = BuildBalancedRows(rows, start, middle);
        var right = BuildBalancedRows(rows, middle + 1, end);
        rows[middle] = new GraphNodeIndexStoredNode<long>(
            middle,
            middle + 1,
            0,
            left,
            right,
            0,
            middle - 31,
            [middle - 31],
            [],
            middle + 1,
            start + 1);

        return middle;
    }

    private static long[] ExhaustiveNearest(
        GraphNodeIndexStoredNode<long>[] rows,
        double origin
    ) => rows
        .OrderBy(row => Math.Abs(row.Coordinates.Span[0] - origin))
        .ThenBy(row => row.Key)
        .Take(5)
        .Select(row => row.Key)

        // WHY: The independent oracle keeps its existing materialization rather than an unproved spread
        // rewrite.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Returns frontier and cursor reservations after a consumer stops an ordered radius stream.</summary>
    [Fact]
    public async Task RadiusAsync_EarlyDisposal_ReleasesPersistentFrontier()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxExaminedTransitions = 100,
            },
            cancellationToken);

        var generation = Guid.NewGuid();
        var root = new GraphNodeIndexStoredNode<long>(
            0,
            2,
            0,
            1,
            2,
            0,
            0,
            [0],
            [],
            2,
            1);

        await fixture.Store.WriteGenerationAsync(
            generation,
            0,
            3,
            Rows(root, Point(1, 1, -1), Point(2, 3, 1)),
            cancellationToken);

        var search = Search(fixture, new GraphNodeIndexStoredGeneration(generation, 0, 3));
        List<long> seen = [];

        // Act
        await foreach (var match in search
            .RadiusAsync(new double[] { 0 }, 2, cancellationToken)

            // WHY: Factory and enumeration share the same token; the producer honors demand cancellation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            seen.Add(match.Node.Key);
            break;
        }

        // Assert
        Assert.Equal(new long[] { 2 }, seen);
        Assert.Equal(0, fixture.Session.Execution.RetainedRecords);
        Assert.True(fixture.Session.Execution.ExaminedTransitions > 0);
    }

    private static GraphNodeIndexKdSearch<int, long> Search(
        Fixture fixture,
        GraphNodeIndexStoredGeneration generation
    ) => new(
        fixture.Store,
        generation,
        new GraphReference<int>(1),
        1,
        Comparer<NodeReference<int, long>>.Create((left, right) => left.Key.CompareTo(right.Key)),
        fixture.Session.Execution);
}
