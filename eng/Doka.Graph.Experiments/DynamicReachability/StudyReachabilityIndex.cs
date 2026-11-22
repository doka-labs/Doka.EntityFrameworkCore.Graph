namespace Doka.Graph.Experiments;

/// <summary>Names explicitly experimental strategies; no value changes the product default.</summary>
internal enum StudyReachabilityStrategy { OnDemand, TargetedClosure, Sv, Sva, Svc }

/// <summary>Consumes current single-source trees; inconclusive support decisions use exact residual search.</summary>
internal sealed class StudyReachabilityIndex
{
    internal const int Seed = 1729;
    internal const int SupportCount = 2;
    internal const int ReselectionInterval = 64;
    internal const int MinimumComponentSize = 4;
    private readonly StudyGraph _graph;
    private readonly Dictionary<long, long> _representatives = [];
    private readonly StudyReachabilityStrategy _strategy;
    private readonly Dictionary<long, (StudyIncrementalSource Forward, StudyIncrementalSource Reverse)> _supports = [];
    private readonly HashSet<long> _targets;
    private int _changes;
    private long _retiredRebuilds;
    private long _retiredRepairs;

    internal StudyReachabilityIndex(
        StudyGraph graph,
        StudyReachabilityStrategy strategy,
        IEnumerable<long>? targetedSources = null
    )
    {
        _graph = graph;
        _strategy = strategy;
        _targets = targetedSources is null
            ? []
            : [.. targetedSources];

        SelectSupports();
    }

    internal long SupportDecisions { get; private set; }
    internal long ResidualSearches { get; private set; }
    internal int TreeCount => _supports.Count * 2;
    internal int RepresentativeCount => _representatives.Count;

    internal int RetainedReachableEntries => _supports.Values.Sum(pair =>
        pair.Forward.ReachableCount + pair.Reverse.ReachableCount);

    internal int RetainedParentEntries => _supports.Values.Sum(pair =>
        pair.Forward.ParentCount + pair.Reverse.ParentCount);

    internal long Repairs => _retiredRepairs
        + _supports.Values.Sum(pair => pair.Forward.Repairs + pair.Reverse.Repairs);

    internal long Rebuilds => _retiredRebuilds
        + _supports.Values.Sum(pair => pair.Forward.Rebuilds + pair.Reverse.Rebuilds);

    internal bool Reachable(
        long source,
        long target
    )
    {
        if (!_graph.Nodes.Contains(source)
            || !_graph.Nodes.Contains(target))
        {
            return false;
        }

        if (_strategy is StudyReachabilityStrategy.TargetedClosure
            && _supports.TryGetValue(source, out var closure))
        {
            SupportDecisions++;

            return closure.Forward.Contains(target);
        }

        if (_strategy is StudyReachabilityStrategy.Svc)
        {
            if (TryRepresentative(source, out var sourceSupport))
            {
                SupportDecisions++;

                return sourceSupport.Forward.Contains(target);
            }

            if (TryRepresentative(target, out var targetSupport))
            {
                SupportDecisions++;

                return targetSupport.Reverse.Contains(source);
            }
        }

        foreach (var support in _supports.Values)
        {
            if (support.Reverse.Contains(source)
                && support.Forward.Contains(target))
            {
                SupportDecisions++;

                return true;
            }

            if ((support.Forward.Contains(source) && !support.Forward.Contains(target))
                || (!support.Reverse.Contains(source) && support.Reverse.Contains(target)))
            {
                SupportDecisions++;

                return false;
            }
        }

        ResidualSearches++;

        return _graph
            .Reach(source)
            .Contains(target);
    }

    internal long[] Reached(
        long source,
        bool reverse = false
    )
    {
        var result = new List<long>();

        // WHY: Accumulate answers in the owned result list before its final numeric ordering.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var node in _graph.Nodes)
        {
            if (reverse
                ? Reachable(node, source)
                : Reachable(source, node))
            {
                result.Add(node);
            }
        }

        result.Sort();

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }

    internal void Insert(
        StudyEdge edge
    )
    {
        _graph.Add(edge);

        foreach (var support in _supports.Values)
        {
            support.Forward.Insert(edge);
            support.Reverse.Insert(edge);
        }

        Changed();
    }

    internal void Delete(
        long id
    )
    {
        var edge = _graph.Remove(id);

        foreach (var support in _supports.Values)
        {
            support.Forward.Delete(edge);
            support.Reverse.Delete(edge);
        }

        Changed();
    }

    internal void RemoveNode(
        long node
    )
    {
        // WHY: A removed support cannot retain a source tree. Explicit node lifecycle is a study
        // rebuild boundary, reported separately from SI edge maintenance.
        _graph.RemoveNode(node);

        foreach (var support in _supports.Values)
        {
            support.Forward.Rebuild();
            support.Reverse.Rebuild();
        }

        SelectSupports();
        Changed();
    }

    private void Changed()
    {
        _changes++;

        if (_strategy is StudyReachabilityStrategy.TargetedClosure)
        {
            // WHY: Keep support creation adjacent to each missing target in this existing set traversal.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in _targets)
            {
                if (!_supports.ContainsKey(source)
                    && _graph.Nodes.Contains(source))
                {
                    AddSupport(source);
                }
            }
        }

        if (_strategy is StudyReachabilityStrategy.Sv or StudyReachabilityStrategy.Sva)
        {
            ExtendRandomSupports();
        }

        if (_changes % ReselectionInterval == 0
            && _strategy is StudyReachabilityStrategy.Sva or StudyReachabilityStrategy.Svc)
        {
            SelectSupports();
        }
    }

    private void SelectSupports()
    {
        if (_strategy is not StudyReachabilityStrategy.Svc)
        {
            _retiredRepairs = Repairs;
            _retiredRebuilds = Rebuilds;
            _supports.Clear();
        }

        if (_strategy is StudyReachabilityStrategy.OnDemand)
        {
            return;
        }

        if (_strategy is StudyReachabilityStrategy.TargetedClosure)
        {
            // WHY: Test membership and create each target support directly during this set traversal.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in _targets)
            {
                if (_graph.Nodes.Contains(source))
                {
                    AddSupport(source);
                }
            }

            return;
        }

        var nodes = _graph
            .Nodes
            .Order()
            .ToArray();

        if (_strategy is StudyReachabilityStrategy.Svc)
        {
            _representatives.Clear();
            var gone = _supports
                .Keys
                .Where(node => !nodes.Contains(node))
                .ToArray();

            foreach (var node in gone)
            {
                var removed = _supports[node];
                _retiredRepairs += removed.Forward.Repairs + removed.Reverse.Repairs;
                _retiredRebuilds += removed.Forward.Rebuilds + removed.Reverse.Rebuilds;
                _supports.Remove(node);
            }

            var assigned = new HashSet<long>();

            foreach (var node in nodes)
            {
                if (assigned.Contains(node))
                {
                    continue;
                }

                // WHY: Exact forward/backward intersection computes an SCC without another graph
                // copy. This explicit study implementation exposes its repeated-traversal build cost.
                var component = _graph.Reach(node);
                component.IntersectWith(_graph.Reach(node, true));
                assigned.UnionWith(component);

                if (component.Count >= MinimumComponentSize)
                {
                    var representative = node;

                    // WHY: Stop at the first existing support in this component before adding another owner.
                    // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
                    foreach (var existing in _supports.Keys)
                    {
                        if (component.Contains(existing))
                        {
                            representative = existing;
                            break;
                        }
                    }

                    if (!_supports.ContainsKey(representative))
                    {
                        AddSupport(representative);
                    }

                    foreach (var member in component)
                    {
                        _representatives[member] = representative;
                    }
                }
            }

            if (_supports.Count == 0)
            {
                foreach (var node in nodes)
                {
                    if (_graph.Adjacent(node, false)
                            .Count
                        > 0
                        && _graph.Adjacent(node, true)
                            .Count
                        > 0)
                    {
                        AddSupport(node);
                        break;
                    }
                }
            }

            return;
        }

        ExtendRandomSupports();
    }

    private void ExtendRandomSupports()
    {
        var nodes = _graph
            .Nodes
            .Order()
            .ToArray();

        var eligible = nodes
            .Where(node => !_supports.ContainsKey(node)
                && (_graph.Adjacent(node, false)
                        .Count
                    != 0
                    || _graph.Adjacent(node, true)
                        .Count
                    != 0))
            .ToArray();

        var random = new Random(Seed + _changes);

        var required = Math.Min(SupportCount - _supports.Count, eligible.Length);

        for (var index = 0; index < required; index++)
        {
            var selected = random.Next(index, eligible.Length);
            (eligible[index], eligible[selected]) = (eligible[selected], eligible[index]);
            AddSupport(eligible[index]);
        }
    }

    private bool TryRepresentative(
        long node,
        out (StudyIncrementalSource Forward, StudyIncrementalSource Reverse) support
    )
    {
        if (_representatives.TryGetValue(node, out var representative)
            && _supports.TryGetValue(representative, out support))
        {
            // WHY: SCC labels are only approximate between refreshes. Both directions must still
            // hold in the maintained trees before their representative may decide a query.
            if (support.Forward.Contains(node)
                && support.Reverse.Contains(node))
            {
                return true;
            }

            _representatives.Remove(node);
        }

        support = default;

        return false;
    }

    private void AddSupport(
        long source
    ) => _supports.Add(
        source,
        (new StudyIncrementalSource(_graph, source, false), new StudyIncrementalSource(_graph, source, true)));
}
