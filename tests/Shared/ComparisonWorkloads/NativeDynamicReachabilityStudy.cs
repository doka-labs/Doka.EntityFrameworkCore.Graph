namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Studies a safe process-local index with complete current-view validation before every use.</summary>
/// <remarks>No Host version or commit proof is invented. Validation cost is part of every operation.</remarks>
internal sealed class NativeDynamicReachabilityStudy
{
    private readonly NativeContext _context;
    private readonly StudyReachabilityStrategy _strategy;

    private StudyGraph? _graph;
    private StudyReachabilityIndex? _index;

    public NativeDynamicReachabilityStudy(
        NativeContext context,
        StudyReachabilityStrategy strategy
    )
    {
        _context = context;
        _strategy = strategy;
    }

    internal int Refreshes { get; private set; }
    internal int Validations { get; private set; }
    internal int MutationUpdates { get; private set; }
    internal int ValidationRows { get; private set; }
    internal int ValidationNodeRows { get; private set; }
    internal int ValidationEdgeRows { get; private set; }

    internal StudyReachabilityIndex Index => _index
        ?? throw new InvalidOperationException("No current native study observation is available.");

    internal async Task<bool> ReachableAsync(
        long source,
        long target,
        CancellationToken cancellationToken
    )
    {
        await ValidateAsync(cancellationToken);

        return Index.Reachable(source, target);
    }

    internal async Task<long[]> ReachedAsync(
        long source,
        bool reverse,
        CancellationToken cancellationToken
    )
    {
        await ValidateAsync(cancellationToken);

        return Index.Reached(source, reverse);
    }

    private async Task ValidateAsync(
        CancellationToken cancellationToken
    )
    {
        var transaction = _context.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The study requires an explicit stable Host read view.");

        if (transaction.GetDbTransaction()
                .IsolationLevel is not IsolationLevel.RepeatableRead)
        {
            throw new InvalidOperationException("This study profile qualifies RepeatableRead only.");
        }

        try
        {
            // WHY: Every qualified study mapping binds this same Host instance role. An absent
            // required graph is an admission failure, not a legitimate empty reachability result.
            if (!await _context
                .Set<NativeGraphInstance>()
                .AsNoTracking()
                .AnyAsync(row => row.Id == 7, cancellationToken))
            {
                throw new InvalidOperationException("The required native study graph instance is absent.");
            }

            var nodes = await _context
                .Set<NativeNode>()
                .AsNoTracking()
                .Where(row => row.GraphId == 7)
                .Select(row => row.Id)
                .OrderBy(id => id)
                .ToArrayAsync(cancellationToken);

            var rows = await _context
                .Set<NativeEdge>()
                .AsNoTracking()
                .Where(row => row.GraphId == 7)
                .OrderBy(row => row.StorageId)
                .Select(row => new
                {
                    row.StorageId,
                    row.FromId,
                    row.ToId,
                })
                .ToArrayAsync(cancellationToken);

            Validations++;
            ValidationRows += 1 + nodes.Length + rows.Length;
            ValidationNodeRows += nodes.Length;
            ValidationEdgeRows += rows.Length;
            var originals = new StudyEdge[rows.Length];

            for (var index = 0; index < rows.Length; index++)
            {
                originals[index] = new StudyEdge(rows[index].StorageId, rows[index].FromId, rows[index].ToId);
            }

            var nodeSet = new HashSet<long>(nodes);

            // WHY: Validate each original endpoint directly so a missing node fails at that original.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var edge in originals)
            {
                if (!nodeSet.Contains(edge.From)
                    || !nodeSet.Contains(edge.To))
                {
                    throw new InvalidOperationException("The study rejects dangling source identity.");
                }
            }

            // WHY: Without a proven all-writer version, unchanged context/transaction identity is not
            // freshness evidence: executed own changes are immediately visible in the same read view.
            if (_graph is not null
                && _index is not null
                && _graph
                    .Nodes
                    .Order()
                    .SequenceEqual(nodes))
            {
                var current = originals.ToDictionary(edge => edge.Id);
                var removed = _graph
                    .Edges
                    .Values
                    .Where(edge => !current.TryGetValue(edge.Id, out var actual)
                        || actual != edge)
                    .ToArray();

                foreach (var edge in removed)
                {
                    _index.Delete(edge.Id);
                    MutationUpdates++;
                }

                foreach (var edge in originals)
                {
                    if (!_graph.Edges.ContainsKey(edge.Id))
                    {
                        _index.Insert(edge);
                        MutationUpdates++;
                    }
                }

                return;
            }

            var graph = new StudyGraph();

            foreach (var node in nodes)
            {
                graph.AddNode(node);
            }

            foreach (var edge in originals)
            {
                graph.Add(edge);
            }

            _graph = graph;
            _index = new StudyReachabilityIndex(graph, _strategy, [1, 4]);
            Refreshes++;
        }
        catch
        {
            // WHY: Failed or canceled validation cannot leave a previously valid cache usable.
            _graph = null;
            _index = null;
            throw;
        }
    }
}
