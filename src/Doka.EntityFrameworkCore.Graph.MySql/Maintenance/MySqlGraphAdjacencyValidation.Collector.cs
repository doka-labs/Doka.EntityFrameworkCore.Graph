namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    internal sealed class Collector<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly long[] _counts = new long[6];
        private readonly GraphExecutionScope _execution;
        private readonly List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> _findings = [];
        private readonly GraphReference<TGraphKey> _graph;
        private readonly GraphValidationOptions _options;
        private bool _disposed;
        private long _total;

        internal Collector(
            GraphReference<TGraphKey> graph,
            GraphValidationOptions options,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _options = options;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var count = _findings.Count;
            _findings.Clear();
            _execution.Release(count);
        }

        internal void Add(
            GraphValidationCode code,
            string message,
            GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>? target = null
        )
        {
            _total = checked(_total + 1);
            _counts[(int)code] = checked(_counts[(int)code] + 1);

            if (_findings.Count >= _options.MaximumFindings)
            {
                return;
            }

            _execution.Retain(1);
            _findings.Add(
                new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                    code,
                    target ?? new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(_graph),
                    message));
        }

        /// <summary>
        /// Composes only retained, complete finer addresses through the shared mapped snapshot authority.
        /// </summary>
        internal GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>? Target(
            MySqlGraphWriteProtection.CurrentPage page,
            int ordinal,
            EdgeKind? kind
        )
        {
            if (_findings.Count >= _options.MaximumFindings)
            {
                return null;
            }

            var source = page.Source;
            var row = page[ordinal];

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            {
                var components = page.Root.Components(source.Key!, row);

                if (components.Any(value => value is null))
                {
                    return null;
                }

                var key = MySqlGraphProjection.Compose<TNodeKey>(source.Key!, components);

                return new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Node(
                    new NodeReference<TGraphKey, TNodeKey>(_graph, key));
            }

            if (kind is not { } actualKind
                || source.SourceKey is not { BindingKind: GraphEndpointBindingKind.Direct } fromDescriptor
                || source.TargetKey is not { BindingKind: GraphEndpointBindingKind.Direct } toDescriptor)
            {
                return null;
            }

            var fromParts = page.Root.Components(fromDescriptor, row);
            var toParts = page.Root.Components(toDescriptor, row);
            var namedParts = source.Key is { } named
                ? page.Root.Components(named, row)
                : null;

            if (fromParts.Any(value => value is null)
                || toParts.Any(value => value is null)
                || namedParts?.Any(value => value is null) is true)
            {
                return null;
            }

            var from = MySqlGraphProjection.Compose<TNodeKey>(fromDescriptor, fromParts);
            var to = MySqlGraphProjection.Compose<TNodeKey>(toDescriptor, toParts);
            var identity = source.Key is { } keyDescriptor
                ? MySqlGraphProjection.Compose<TEdgeKey>(
                    keyDescriptor,
                    namedParts
                    ?? throw Invalid("A named finding lost its complete actual key coordinates."))
                : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, actualKind);

            return new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Edge(
                new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(_graph, identity, from, to, actualKind));
        }

        internal Inspection<TGraphKey, TNodeKey, TEdgeKey> Complete(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            GraphValidationAreas validated
        )
        {
            List<GraphValidationIssueCount> counts = [];

            for (var index = 0; index < _counts.Length; index++)
            {
                if (_counts[index] != 0)
                {
                    counts.Add(
                        new GraphValidationIssueCount(
                            (GraphValidationCode)index,
                            GraphCount.Exact(_counts[index])));
                }
            }

            var observation = new GraphMaintenanceObservation(
                GraphMaintenanceReadBasis.QualifiedWriteScope,
                "Complete current native scope and source barriers held in the Host transaction.");

            var report = new GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>(
                _graph,
                _options.Areas,
                validated,
                observation,
                _findings,
                counts,
                _total);

            return new Inspection<TGraphKey, TNodeKey, TEdgeKey>(this, scope, report);
        }
    }
}
