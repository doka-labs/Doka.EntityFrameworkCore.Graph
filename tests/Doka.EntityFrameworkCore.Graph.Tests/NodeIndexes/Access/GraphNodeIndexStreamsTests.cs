namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphNodeIndexStreamsTests
{
    [Fact]
    public async Task Dispose_Cursor_ForwardsEachReleaseToTheSourceEnumerator()
    {
        // Arrange
        var source = new TrackedSource([1, 2]);
        var cursor = new GraphNodeIndexStreams<int>(source).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(3, source.Disposals);
    }

    [Fact]
    public async Task MoveNextAsync_UndisposedCursor_ReadsTheSourceWithoutReleasingIt()
    {
        // Arrange
        var source = new TrackedSource([1, 2]);
        var cursor = new GraphNodeIndexStreams<int>(source).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        // Act
        var moved = await cursor.MoveNextAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal(1, cursor.Current);
        Assert.Equal(0, source.Disposals);
        ((IDisposable)cursor).Dispose();
        Assert.Equal(1, source.Disposals);
    }

    private sealed class TrackedSource : IEnumerable<int>
    {
        private readonly int[] _values;

        internal TrackedSource(
            int[] values
        )
        {
            _values = values;
        }

        internal int Disposals { get; private set; }

        public IEnumerator<int> GetEnumerator() => new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Enumerator : IEnumerator<int>
        {
            private readonly TrackedSource _owner;
            private int _index = -1;

            internal Enumerator(
                TrackedSource owner
            )
            {
                _owner = owner;
            }

            public int Current => _owner._values[_index];

            object IEnumerator.Current => Current;

            public bool MoveNext() => ++_index < _owner._values.Length;

            public void Reset() => _index = -1;

            public void Dispose() => _owner.Disposals++;
        }
    }
}
