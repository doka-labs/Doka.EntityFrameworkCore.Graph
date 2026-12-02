namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Prepares only after admission and replaces raw scalars with the immutable Core profile.</summary>
    private sealed class RawDurationSource : IGraphDurationContributionSource, IDisposable
    {
        private readonly GraphExecutionScope _owner;
        private readonly GraphTimePolicy _policy;
        private readonly bool _requireFifo;

        private readonly List<RawSection> _rows;
        private bool _disposed;
        private GraphDurationProfile? _profile;
        private long _retained;

        public RawDurationSource(
            GraphExecutionScope owner,
            GraphTimePolicy policy,
            bool requireFifo
        )
        {
            _owner = owner;
            _policy = policy;
            _requireFifo = requireFifo;
            _rows = [];
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _rows.Clear();
            _rows.TrimExcess();
            _profile = null;
            _owner.Release(_retained);
            _retained = 0;
        }

        public ValueTask<IGraphDurationContributionCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            execution.Checkpoint(cancellationToken);

            if (!ReferenceEquals(_owner, execution))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A duration source cannot cross its actual journey execution.");
            }

            if (_profile is null)
            {
                Prepare(cancellationToken);
            }

            return new GraphDurationProfileSource(_profile!).OpenAsync(demand, execution, cancellationToken);
        }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal void Append(
            IReadOnlyList<GraphRoleDescriptor> roles,
            object?[] values
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var count = values.Length + 1L;
            _owner.Retain(count);
            _retained += count;
            _rows.Add(new RawSection(roles, values));
        }

        private void Prepare(
            CancellationToken cancellationToken
        )
        {
            var temporary = checked(_rows.Count * 3L + 1);
            _owner.Retain(temporary);

            try
            {
                var sections = new GraphDurationSection[_rows.Count];

                for (var index = 0; index < _rows.Count; index++)
                {
                    _owner.Checkpoint(cancellationToken);
                    sections[index] = GraphRelationalFeatureDecoding.DecodeSection(
                        _rows[index].Roles,
                        _rows[index].Values);
                }

                var profile = GraphDurationProfile.Create(sections, _policy, _requireFifo);
                _profile = profile;
                _rows.Clear();
                _rows.TrimExcess();
                _owner.Release(_retained + temporary - profile.Count);
                _retained = profile.Count;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Release(_owner, temporary, primary));

                throw;
            }
        }
    }
}
