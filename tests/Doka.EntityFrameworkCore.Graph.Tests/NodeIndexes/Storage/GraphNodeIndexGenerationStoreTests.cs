namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises real generation storage, publication and rollback using native SQLite tables.</summary>
public sealed partial class GraphNodeIndexGenerationStoreTests
{
    private static GraphNodeIndexStoredNode<long> Point(
        long ordinal,
        long key,
        double coordinate
    ) => new(
        ordinal,
        key,
        0,
        null,
        null,
        0,
        coordinate,
        [coordinate],
        [],
        key,
        key);

    private static GraphNodeIndexStoredNode<long> Ordered(
        long ordinal,
        long key,
        string value
    ) => new(
        ordinal,
        key,
        0,
        null,
        null,
        0,
        0,
        [],
        [value]);

    private static AsyncRows Rows(
        params GraphNodeIndexStoredNode<long>[] rows
    ) => new(rows);

    private sealed class AsyncRows : IAsyncEnumerable<GraphNodeIndexStoredNode<long>>
    {
        private readonly GraphNodeIndexStoredNode<long>[] _rows;

        internal AsyncRows(
            GraphNodeIndexStoredNode<long>[] rows
        )
        {
            _rows = rows;
        }

        public IAsyncEnumerator<GraphNodeIndexStoredNode<long>> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => new Cursor(_rows, cancellationToken);

        private sealed class Cursor : IAsyncEnumerator<GraphNodeIndexStoredNode<long>>
        {
            private readonly CancellationToken _cancellationToken;
            private readonly GraphNodeIndexStoredNode<long>[] _rows;
            private int _index = -1;

            internal Cursor(
                GraphNodeIndexStoredNode<long>[] rows,
                CancellationToken cancellationToken
            )
            {
                _rows = rows;
                _cancellationToken = cancellationToken;
            }

            public GraphNodeIndexStoredNode<long> Current => _rows[_index];

            public ValueTask<bool> MoveNextAsync()
            {
                _cancellationToken.ThrowIfCancellationRequested();

                return ValueTask.FromResult(++_index < _rows.Length);
            }

            // WHY: Disposal owns no resources and deliberately cannot be canceled.
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class TestBoundary : GraphRelationalMutationBoundary
    {
        internal override bool HasQualifiedRollbackMarker => true;
        internal override bool MarkerCreationAttempted => true;
        internal int PrivateEffectCalls { get; private set; }
        internal override bool EffectsMayHaveDispatched => PrivateEffectCalls > 0;
        internal override void BeforePrivateEffect() => PrivateEffectCalls++;
    }

    /// <summary>Defines one typed graph for the storage fixture.</summary>
    public sealed class StorageGraph : GraphAccess<int, long>;

    /// <summary>Retains Host identity, source coordinates, and unrelated mutable payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the converter-backed canonical node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the single spatial axis.</summary>
        public double X { get; set; }

        /// <summary>Gets or sets unrelated Host payload.</summary>
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>Owns an explicit graph-instance source in the test model.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Scope
    {
        /// <summary>Gets or sets the complete graph-instance key.</summary>
        public int Id { get; set; }
    }
}
