namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures compact k-d construction and exact queries against independent linear point storage.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("NodeIndex", "KdCore")]
public class NodeIndexKdBenchmarks
{
    private static readonly double[] s_point = [3, -7];
    private static readonly double[] s_lower = [-40, -30];
    private static readonly double[] s_upper = [60, 80];

    private static readonly IComparer<NodeReference<int, int>> s_order =
        Comparer<NodeReference<int, int>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private double[] _coordinates = [];
    private GraphKdPoint<int, int>[] _points = [];
    private GraphKdIndex<int, int>? _tree;

    /// <summary>Gets or sets the point population; the large case runs only on requested measurements.</summary>
    [Params(256, 100000)]
    public int Nodes { get; set; } = 256;

    /// <summary>Gets or sets the construction or exact query being compared on identical points.</summary>
    [Params("build", "nearest", "radius", "box")]
    public string Operation { get; set; } = "build";

    /// <summary>Builds exact integer-coordinate inputs and checks the selected query before measurement.</summary>
    [GlobalSetup]
    public void Setup()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Nodes);

        if (Operation is not ("build" or "nearest" or "radius" or "box"))
        {
            throw new ArgumentException("The k-d workload operation is unknown.");
        }

        _coordinates = new double[checked(Nodes * 2)];
        _points = new GraphKdPoint<int, int>[Nodes];

        // WHY: Exact bounded integer coordinates let the independent oracle compare squared distances as long.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Nodes; index++)
        {
            _coordinates[index * 2] = index * 73 % 1021 - 510;
            _coordinates[index * 2 + 1] = index * 193 % 1031 - 515;
            _points[index] = new GraphKdPoint<int, int>(
                new NodeReference<int, int>(new GraphReference<int>(1), index + 1),
                _coordinates.AsSpan(index * 2, 2));
        }

        _tree = Build();

        if (Operation is not "build"
            && !ReadReferenceKeys()
                .SequenceEqual(ReadCandidateKeys()))
        {
            throw new InvalidOperationException("The k-d query disagrees with its independent linear oracle.");
        }
    }

    /// <summary>Measures capture-only flat storage, or a complete independent scan over that storage.</summary>
    [Benchmark(Baseline = true)]
    public object Reference() => Operation is "build"
        ? _coordinates.Clone()
        : ReadReferenceKeys();

    /// <summary>Measures capture plus balanced-tree construction, or the actual public k-d query.</summary>
    [Benchmark]
    public object Candidate() => Operation is "build"
        ? Build()
        : ReadCandidateKeys();

    internal int[] ReadCandidateKeys()
    {
        var tree = _tree ?? throw new InvalidOperationException("The k-d workload has not initialized.");
        var matches = Operation switch
        {
            "nearest" => tree.Nearest(s_point, 16, CancellationToken.None),
            "radius" => tree.WithinRadius(s_point, 75, CancellationToken.None),
            "box" => tree.WithinRange(s_lower, s_upper, CancellationToken.None),
            _ => throw new InvalidOperationException("Construction does not produce a query result."),
        };

        var keys = new int[matches.Count];

        // WHY: Materialize only the requested result shape, equally observable by both benchmark methods.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < keys.Length; index++)
        {
            keys[index] = matches[index].Node.Key;
        }

        return keys;
    }

    internal int[] ReadReferenceKeys()
    {
        if (Operation is "box")
        {
            return ScanBox();
        }

        var nearest = Operation is "nearest";
        var distances = new List<(long Distance, int Key)>(
            nearest
                ? 16
                : 0);

        // WHY: This reference visits every raw point and never uses production pruning or distance helpers.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Nodes; index++)
        {
            var x = (long)_coordinates[index * 2];
            var y = (long)_coordinates[index * 2 + 1];

            var dx = x - 3;
            var dy = y + 7;
            var value = (Distance: dx * dx + dy * dy, Key: index + 1);

            if (nearest)
            {
                var position = 0;

                while (position < distances.Count
                    && distances[position]
                        .CompareTo(value)
                    < 0)
                {
                    position++;
                }

                if (position < 16)
                {
                    if (distances.Count == 16)
                    {
                        distances.RemoveAt(15);
                    }

                    distances.Insert(position, value);
                }
            }
            else if (value.Distance <= 75L * 75)
            {
                distances.Add(value);
            }
        }

        if (!nearest)
        {
            distances.Sort();
        }

        var keys = new int[distances.Count];

        // WHY: The sorted oracle already owns its complete finite output order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < keys.Length; index++)
        {
            keys[index] = distances[index].Key;
        }

        return keys;
    }

    private int[] ScanBox()
    {
        var result = new List<int>();

        // WHY: Monotonic source identities already match the requested unique node order for box output.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Nodes; index++)
        {
            var x = _coordinates[index * 2];
            var y = _coordinates[index * 2 + 1];

            if (x is >= -40 and <= 60
                && y is >= -30 and <= 80)
            {
                result.Add(index + 1);
            }
        }

        return [.. result];
    }

    private GraphKdIndex<int, int> Build() => new(
        2,
        _points,
        s_order,
        EqualityComparer<NodeReference<int, int>>.Default,
        CancellationToken.None);
}
