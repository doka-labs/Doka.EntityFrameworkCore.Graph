namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Measures ordered-index operations against an independent sorted-array representation.</summary>
[MemoryDiagnoser]
[BenchmarkCategory("NodeIndex", "OrderedCore")]
public class NodeIndexOrderedBenchmarks
{
    private static readonly GraphReference<int> s_graph = new(1);
    private static readonly GraphQueryOptions s_options = new();

    private static readonly IComparer<NodeReference<int, int>> s_order =
        Comparer<NodeReference<int, int>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private (long SortKey, int Node)[] _raw = [];
    private (long SortKey, int Node)[] _reference = [];
    private GraphOrderedIndex<int, int, long>? _tree;

    /// <summary>Gets or sets the explicit population; the large case runs only on requested measurements.</summary>
    [Params(256, 100000)]
    public int Nodes { get; set; } = 256;

    /// <summary>Gets or sets construction, duplicate-key lookup, range search, or a restored point update.</summary>
    [Params("build", "find", "range", "update")]
    public string Operation { get; set; } = "build";

    /// <summary>Builds duplicate sort keys and validates the selected ordered result before measurement.</summary>
    [GlobalSetup]
    public void Setup()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Nodes);

        if (Operation is not ("build" or "find" or "range" or "update"))
        {
            throw new ArgumentException("The ordered workload operation is unknown.");
        }

        _raw = new (long, int)[Nodes];

        // WHY: Duplicate keys exercise the complete node tie order rather than a unique-key shortcut.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Nodes; index++)
        {
            _raw[index] = (index * 37 % 97, index + 1);
        }

        _reference = BuildReference();
        _tree = BuildCandidate();

        if (Operation is not "build"
            && !ReadReferenceKeys()
                .SequenceEqual(ReadCandidateKeys()))
        {
            throw new InvalidOperationException("The ordered query disagrees with its independent array oracle.");
        }
    }

    /// <summary>Measures a sorted-array build, scan lookup/range, or update followed by restoration.</summary>
    [Benchmark(Baseline = true)]
    public object Reference() => Operation is "build"
        ? BuildReference()
        : ReadReferenceKeys();

    /// <summary>Measures actual ordered-index construction, query, or update followed by restoration.</summary>
    [Benchmark]
    public object Candidate() => Operation is "build"
        ? BuildCandidate()
        : ReadCandidateKeys();

    internal int[] ReadCandidateKeys()
    {
        var tree = _tree ?? throw new InvalidOperationException("The ordered workload has not initialized.");

        if (Operation is "update")
        {
            var reference = new NodeReference<int, int>(s_graph, Nodes / 2 + 1);
            var original = _raw[reference.Key - 1].SortKey;
            tree.Set(reference, -1, CancellationToken.None);

            try
            {
                return Keys(tree.Find(-1, s_options, CancellationToken.None));
            }
            finally
            {
                // WHY: Both measured update variants restore the original input before the next invocation.
                tree.Set(reference, original, CancellationToken.None);
            }
        }

        return Operation switch
        {
            "find" => Keys(tree.Find(42, s_options, CancellationToken.None)),
            "range" => Keys(
                tree.Range(
                    20,
                    true,
                    30,
                    true,
                    false,
                    s_options,
                    CancellationToken.None)),
            _ => throw new InvalidOperationException("Construction does not produce a query result."),
        };
    }

    internal int[] ReadReferenceKeys()
    {
        if (Operation is "update")
        {
            SetReference(-1);

            try
            {
                return ScanReference(-1, -1);
            }
            finally
            {
                // WHY: Restoration is included in both measurements; every invocation starts from equal data.
                SetReference(_raw[Nodes / 2].SortKey);
            }
        }

        return Operation switch
        {
            "find" => ScanReference(42, 42),
            "range" => ScanReference(20, 30),
            _ => throw new InvalidOperationException("Construction does not produce a query result."),
        };
    }

    private (long SortKey, int Node)[] BuildReference()
    {
        var result = ((long SortKey, int Node)[])_raw.Clone();
        Array.Sort(result);

        return result;
    }

    private GraphOrderedIndex<int, int, long> BuildCandidate()
    {
        var result = new GraphOrderedIndex<int, int, long>(
            s_graph,
            Comparer<long>.Default,
            s_order,
            EqualityComparer<NodeReference<int, int>>.Default,
            EqualityComparer<int>.Default);

        // WHY: Exercise the real incremental ordered-index build with the same captured insertion order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _raw.Length; index++)
        {
            result.Set(
                new NodeReference<int, int>(s_graph, _raw[index].Node),
                _raw[index].SortKey,
                CancellationToken.None);
        }

        return result;
    }

    private int[] ScanReference(
        long lower,
        long upper
    )
    {
        var result = new List<int>();

        var lowerBound = 0;
        var upperBound = _reference.Length;

        // WHY: A sorted-array reference uses binary lower-bound lookup; it is not padded with a full scan.
        while (lowerBound < upperBound)
        {
            var middle = lowerBound + (upperBound - lowerBound) / 2;

            if (_reference[middle].SortKey < lower)
            {
                lowerBound = middle + 1;
            }
            else
            {
                upperBound = middle;
            }
        }

        // WHY: Only the requested contiguous range is visited after the independent binary lookup.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = lowerBound; index < _reference.Length && _reference[index].SortKey <= upper; index++)
        {
            result.Add(_reference[index].Node);
        }

        return [.. result];
    }

    private void SetReference(
        long value
    )
    {
        // WHY: The sorted-array oracle locates an arbitrary middle identity before shifting its changed position.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _reference.Length; index++)
        {
            if (_reference[index].Node != Nodes / 2 + 1)
            {
                continue;
            }

            var replacement = (SortKey: value, Node: Nodes / 2 + 1);
            var position = index;

            // WHY: Point replacement in a sorted array shifts only the intervening segment; no full sort is needed.
            while (position > 0
                && _reference[position - 1]
                    .CompareTo(replacement)
                > 0)
            {
                _reference[position] = _reference[position - 1];
                position--;
            }

            while (position + 1 < _reference.Length
                && _reference[position + 1]
                    .CompareTo(replacement)
                < 0)
            {
                _reference[position] = _reference[position + 1];
                position++;
            }

            _reference[position] = replacement;

            return;
        }

        throw new InvalidOperationException("The reference update node is missing.");
    }

    private static int[] Keys(
        IEnumerable<GraphOrderedEntry<int, int, long>> entries
    )
    {
        var result = new List<int>();

        // WHY: Consume each lazy entry once without adding a LINQ projection iterator to the measured operation.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var entry in entries)
        {
            result.Add(entry.Reference.Key);
        }

        return [.. result];
    }
}
