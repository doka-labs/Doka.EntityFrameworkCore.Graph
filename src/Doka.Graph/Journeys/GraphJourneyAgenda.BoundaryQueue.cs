namespace Doka.Graph;

internal sealed partial class GraphJourneyAgenda<TNodeKey, TEdgeKey>
{
    /// <summary>Keeps optional boundary storage out of ordinary heap entries and ordinary FIFO rotation.</summary>
    private sealed class BoundaryQueue
    {
        private readonly Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>? _fifo;

        internal BoundaryQueue(
            bool optimize
        )
        {
            if (optimize)
            {
                Ordered = new PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>();
            }
            else
            {
                _fifo = new Queue<GraphJourneyWork<TNodeKey, TEdgeKey>>();
            }
        }

        internal int Capacity => Ordered?.EnsureCapacity(0) ?? _fifo!.EnsureCapacity(0);

        internal PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority>? Ordered
        {
            get;
            private set;
        }

        internal GraphJourneyPriority? Minimum => Ordered is { } queue && queue.TryPeek(out _, out var priority)
            ? priority
            : null;

        internal void PublishOrdered(
            PriorityQueue<GraphJourneyWork<TNodeKey, TEdgeKey>, GraphJourneyPriority> replacement
        ) => Ordered = replacement;

        internal void Enqueue(
            GraphJourneyWork<TNodeKey, TEdgeKey> work
        )
        {
            if (_fifo is { } fifo)
            {
                fifo.Enqueue(work);
            }
            else
            {
                Ordered!.Enqueue(work, work.Priority);
            }
        }

        internal GraphJourneyWork<TNodeKey, TEdgeKey>? Take()
        {
            return _fifo switch
            {
                { } fifo when fifo.TryDequeue(out var next) => next,
                not null => null,
                _ when Ordered!.TryDequeue(out var first, out _) => first,
                _ => null,
            };
        }
    }
}
