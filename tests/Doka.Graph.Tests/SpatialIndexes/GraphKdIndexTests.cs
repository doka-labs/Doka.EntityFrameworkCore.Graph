namespace Doka.Graph.Tests;

/// <summary>Qualifies spatial searches against independent reference calculations and adversarial inputs.</summary>
public sealed partial class GraphKdIndexTests
{
    private static readonly IComparer<NodeReference<int, int>> s_order =
        Comparer<NodeReference<int, int>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private static readonly IEqualityComparer<NodeReference<int, int>> s_equality =
        EqualityComparer<NodeReference<int, int>>.Default;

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
