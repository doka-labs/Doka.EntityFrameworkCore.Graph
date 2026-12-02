namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    private sealed class ObservedSequence : IEnumerable<ModificationCommandBatch>
    {
        private readonly ModificationCommandBatch _batch;

        public ObservedSequence(
            ModificationCommandBatch batch
        )
        {
            _batch = batch;
        }

        internal string? Boundary { get; init; }
        internal Exception? Failure { get; init; }
        internal Exception? DisposeFailure { get; init; }
        internal int CurrentReads { get; private set; }
        internal int Disposals { get; private set; }

        public IEnumerator<ModificationCommandBatch> GetEnumerator()
        {
            if (Boundary is "enumerator")
            {
                throw Failure ?? new InvalidOperationException();
            }

            return new Iterator(this, _batch);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Iterator
            : IEnumerator<ModificationCommandBatch>
        {
            // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
            // ReSharper disable once ReplaceWithFieldKeyword
            private readonly ModificationCommandBatch _batch;
            private readonly ObservedSequence _source;

            private bool _moved;

            public Iterator(
                ObservedSequence source,
                ModificationCommandBatch batch
            )
            {
                _source = source;
                _batch = batch;
            }

            public ModificationCommandBatch Current
            {
                get
                {
                    _source.CurrentReads++;

                    if (_source.Boundary is "current")
                    {
                        throw _source.Failure ?? new InvalidOperationException();
                    }

                    return _batch;
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (_source.Boundary is "move")
                {
                    throw _source.Failure ?? new InvalidOperationException();
                }

                var moved = !_moved;
                _moved = true;

                return moved;
            }

            public void Reset() => throw new NotSupportedException();

            public void Dispose()
            {
                _source.Disposals++;

                if (_source.Boundary is "dispose"
                    || _source.DisposeFailure is not null)
                {
                    throw _source.DisposeFailure ?? _source.Failure ?? new InvalidOperationException();
                }
            }
        }
    }
}
