namespace Doka.Graph;

public sealed partial class GraphKdIndex<TGraphKey, TNodeKey>
{
    /// <summary>Owns one query's candidate heap, exact ordering and traversal without mutating the index.</summary>
    private sealed class Search
    {
        private readonly List<Candidate> _candidates;
        private readonly int? _capacity;
        private readonly GraphExecutionScope _execution;
        private readonly GraphKdIndex<TGraphKey, TNodeKey> _index;
        private readonly double[] _origin;
        private long _retainedCandidates;

        internal Search(
            GraphKdIndex<TGraphKey, TNodeKey> index,
            double[] origin,
            GraphExecutionScope execution,
            int? capacity
        )
        {
            _index = index;
            _origin = origin;
            _execution = execution;
            _capacity = capacity;
            _candidates = capacity is { } count
                ? new List<Candidate>(count)
                : [];
        }

        internal void VisitNearest(
            int? ordinal
        )
        {
            if (ordinal is not { } present)
            {
                return;
            }

            _execution.Retain(1, GraphRetainedRole.Scratch);

            try
            {
                _execution.AcquireTransition();
                var node = _index._nodes[present];
                var coordinates = Coordinates(node.Point);
                var bounds = GraphKdDistance.Measure(_origin, coordinates);
                AddNearest(new Candidate(node.Point, bounds));
                var split = coordinates[node.Axis];
                var below = _origin[node.Axis] <= split;

                VisitNearest(
                    below
                        ? node.Left
                        : node.Right);

                // WHY: The worst retained candidate bounds the opposite half-space; equality must retain node ties.
                if (_candidates.Count < _capacity
                    || GraphKdDistance.PlaneWithinPoint(
                        _origin,
                        node.Axis,
                        split,
                        Coordinates(_candidates[0].Point),
                        _candidates[0].Bounds))
                {
                    VisitNearest(
                        below
                            ? node.Right
                            : node.Left);
                }
            }
            finally
            {
                _execution.Release(1, GraphRetainedRole.Scratch);
            }
        }

        internal void VisitRadius(
            int? ordinal,
            double radius
        )
        {
            if (ordinal is not { } present)
            {
                return;
            }

            _execution.Retain(1, GraphRetainedRole.Scratch);

            try
            {
                _execution.AcquireTransition();
                var node = _index._nodes[present];
                var coordinates = Coordinates(node.Point);
                var bounds = GraphKdDistance.Measure(_origin, coordinates);

                if (GraphKdDistance.WithinRadius(_origin, coordinates, bounds, radius))
                {
                    AddUnbounded(new Candidate(node.Point, bounds));
                }

                var split = coordinates[node.Axis];
                var below = _origin[node.Axis] <= split;
                VisitRadius(
                    below
                        ? node.Left
                        : node.Right,
                    radius);

                if (GraphKdDistance.PlaneWithinRadius(_origin[node.Axis], split, radius))
                {
                    VisitRadius(
                        below
                            ? node.Right
                            : node.Left,
                        radius);
                }
            }
            finally
            {
                _execution.Release(1, GraphRetainedRole.Scratch);
            }
        }

        internal void VisitRange(
            int? ordinal,
            double[] upper
        )
        {
            if (ordinal is not { } present)
            {
                return;
            }

            _execution.Retain(1, GraphRetainedRole.Scratch);

            try
            {
                _execution.AcquireTransition();
                var node = _index._nodes[present];
                var coordinates = Coordinates(node.Point);
                var matches = true;

                // WHY: A point must satisfy every inclusive axis bound; no pair objects are needed.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var axis = 0; axis < _index.Dimensions; axis++)
                {
                    if (coordinates[axis] < _origin[axis]
                        || coordinates[axis] > upper[axis])
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                {
                    AddUnbounded(new Candidate(node.Point, default));
                }

                if (_origin[node.Axis] <= coordinates[node.Axis])
                {
                    VisitRange(node.Left, upper);
                }

                if (upper[node.Axis] >= coordinates[node.Axis])
                {
                    VisitRange(node.Right, upper);
                }
            }
            finally
            {
                _execution.Release(1, GraphRetainedRole.Scratch);
            }
        }

        internal ReadOnlyCollection<GraphKdMatch<TGraphKey, TNodeKey>> Complete(
            bool orderByDistance
        )
        {
            GraphKdSort.Sort(
                CollectionsMarshal.AsSpan(_candidates),
                (left, right) => orderByDistance
                    ? Compare(left, right)
                    : _index._nodeOrder.Compare(_index._references[left.Point], _index._references[right.Point]),
                _execution);

            _execution.Retain(_candidates.Count, GraphRetainedRole.ProjectionRow);

            try
            {
                var matches = new GraphKdMatch<TGraphKey, TNodeKey>[_candidates.Count];

                // WHY: Only requested matches become result records; internal tree nodes remain compact.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < matches.Length; index++)
                {
                    _execution.Checkpoint();
                    var point = _candidates[index].Point;
                    matches[index] = new GraphKdMatch<TGraphKey, TNodeKey>(
                        _index._references[point],
                        _index._coordinates.AsMemory(point * _index.Dimensions, _index.Dimensions),
                        orderByDistance
                            ? GraphKdDistance.Display(_origin, Coordinates(point))
                            : null);
                }

                return Array.AsReadOnly(matches);
            }
            finally
            {
                // WHY: Returned values transfer to the caller; the search no longer owns their retention ledger.
                _execution.Release(_candidates.Count, GraphRetainedRole.ProjectionRow);
            }
        }

        internal void ReleaseCandidates()
        {
            if (_capacity is null)
            {
                _execution.Release(_retainedCandidates, GraphRetainedRole.Scratch);
                _retainedCandidates = 0;
            }
        }

        private void AddUnbounded(
            Candidate candidate
        )
        {
            _execution.Retain(1, GraphRetainedRole.Scratch);
            _retainedCandidates++;
            _candidates.Add(candidate);
        }

        private void AddNearest(
            Candidate candidate
        )
        {
            if (_candidates.Count < _capacity)
            {
                _candidates.Add(candidate);
                var child = _candidates.Count - 1;

                // WHY: A maximum heap keeps only k candidates and exposes the worst retained match in O(1).
                while (child > 0)
                {
                    var parent = (child - 1) / 2;

                    if (Compare(_candidates[child], _candidates[parent]) <= 0)
                    {
                        break;
                    }

                    (_candidates[child], _candidates[parent]) = (_candidates[parent], _candidates[child]);
                    child = parent;
                }

                return;
            }

            if (Compare(candidate, _candidates[0]) >= 0)
            {
                return;
            }

            _candidates[0] = candidate;
            var current = 0;

            while (current < _candidates.Count / 2)
            {
                var child = checked(current * 2 + 1);

                if (child + 1 < _candidates.Count
                    && Compare(_candidates[child + 1], _candidates[child]) > 0)
                {
                    child++;
                }

                if (Compare(_candidates[current], _candidates[child]) >= 0)
                {
                    break;
                }

                (_candidates[current], _candidates[child]) = (_candidates[child], _candidates[current]);
                current = child;
            }
        }

        private int Compare(
            Candidate left,
            Candidate right
        )
        {
            var comparison = GraphKdDistance.Compare(
                _origin,
                Coordinates(left.Point),
                left.Bounds,
                Coordinates(right.Point),
                right.Bounds);

            return comparison is 0
                ? _index._nodeOrder.Compare(_index._references[left.Point], _index._references[right.Point])
                : comparison;
        }

        private ReadOnlySpan<double> Coordinates(
            int point
        ) => _index._coordinates.AsSpan(point * _index.Dimensions, _index.Dimensions);
    }

    private readonly struct Candidate
    {
        internal Candidate(
            int point,
            GraphKdDistance.Bounds bounds
        )
        {
            Point = point;
            Bounds = bounds;
        }

        internal int Point { get; }
        internal GraphKdDistance.Bounds Bounds { get; }
    }
}
