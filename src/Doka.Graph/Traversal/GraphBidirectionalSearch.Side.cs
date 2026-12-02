namespace Doka.Graph;

internal sealed partial class GraphBidirectionalSearch<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Owns each map/frontier/witness record; Boolean searches allocate no predecessor arena.</summary>
    private sealed class Side : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Queue<Pending> _frontier = new();
        private readonly Dictionary<TNodeKey, int> _known;
        private readonly List<WitnessRow>? _witnesses;
        private int _frontierCapacity;
        private int _mapCapacity;
        private long _owned;
        private int _witnessCapacity;

        internal Side(
            GraphExecutionScope execution,
            IEqualityComparer<TNodeKey> comparer,
            bool witnesses
        )
        {
            _execution = execution;
            _known = new Dictionary<TNodeKey, int>(comparer);
            _witnesses = witnesses
                ? []
                : null;
        }

        internal int Count => _frontier.Count;
        internal int Depth { get; set; }

        public void Dispose()
        {
            _known.Clear();
            _witnesses?.Clear();
            _frontier.Clear();
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.StructuralPairMap, _mapCapacity, 0);
            _execution.Observations?.ChangeCapacity(
                GraphObservationStorage.StructuralPairFrontier,
                _frontierCapacity,
                0);

            _execution.Observations?.ChangeCapacity(GraphObservationStorage.StructuralPairWitness, _witnessCapacity, 0);
            _mapCapacity = 0;
            _frontierCapacity = 0;
            _witnessCapacity = 0;
            var count = _owned;
            _owned = 0;
            _execution.Release(count);
        }

        internal void Seed(
            TNodeKey key
        ) => Add(key, 0, -1, default!, default, false);

        internal void Discover(
            in GraphArc<TNodeKey, TEdgeKey> arc,
            Pending parent
        )
        {
            if (!_known.ContainsKey(arc.Neighbor))
            {
                Add(arc.Neighbor, checked(parent.Depth + 1), parent.Witness, arc.EdgeKey, arc.Kind, arc.IsReversed);
            }
        }

        internal bool TryDepth(
            TNodeKey key,
            out int depth
        )
        {
            if (_known.TryGetValue(key, out var value))
            {
                depth = _witnesses is null
                    ? value
                    : _witnesses[value].Depth;

                return true;
            }

            depth = 0;

            return false;
        }

        internal Pending Begin() => _frontier.Dequeue();

        internal void End()
        {
            _owned--;
            _execution.Release(1);
        }

        internal WitnessRow Witness(
            TNodeKey key
        ) => _witnesses![_known[key]];

        internal WitnessRow Witness(
            int index
        ) => _witnesses![index];

        private void Add(
            TNodeKey key,
            int depth,
            int parent,
            TEdgeKey edge,
            EdgeKind kind,
            bool reversed
        )
        {
            var index = _witnesses?.Count ?? -1;
            Reserve();
            _known.Add(
                key,
                _witnesses is null
                    ? depth
                    : index);

            if (_witnesses is not null)
            {
                Reserve();
                _witnesses.Add(new WitnessRow(key, depth, parent, edge, kind, reversed));
            }

            Reserve();
            _frontier.Enqueue(new Pending(key, depth, index));

            if (_execution.Observations is { } observations)
            {
                var map = _known.EnsureCapacity(0);
                var frontier = _frontier.EnsureCapacity(0);
                var witnesses = _witnesses?.Capacity ?? 0;
                observations.ChangeCapacity(GraphObservationStorage.StructuralPairMap, _mapCapacity, map);
                observations.ChangeCapacity(
                    GraphObservationStorage.StructuralPairFrontier,
                    _frontierCapacity,
                    frontier);

                observations.ChangeCapacity(GraphObservationStorage.StructuralPairWitness, _witnessCapacity, witnesses);
                _mapCapacity = map;
                _frontierCapacity = frontier;
                _witnessCapacity = witnesses;
            }
        }

        private void Reserve()
        {
            _execution.Retain(1);
            _owned++;
        }
    }
}
