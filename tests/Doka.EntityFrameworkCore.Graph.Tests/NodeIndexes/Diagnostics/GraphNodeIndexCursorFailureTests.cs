namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Preserves the exact primary failure when a captured index cursor also fails during cleanup.</summary>
public sealed class GraphNodeIndexCursorFailureTests
{
    /// <summary>Identifies each deliberately failing producer boundary.</summary>
    public enum FailureAt
    {
        /// <summary>Fails while advancing the cursor.</summary>
        Move,

        /// <summary>Fails while reading the advanced current value.</summary>
        Current,

        /// <summary>Fails while validating the original rental after a successful move.</summary>
        Validation,
    }

    /// <summary>Move, Current, and post-move validation failures must survive required cursor disposal.</summary>
    /// <param name="failureAt">The actual failure boundary inside the result stream.</param>
    [Theory]
    [InlineData(FailureAt.Move)]
    [InlineData(FailureAt.Current)]
    [InlineData(FailureAt.Validation)]
    public async Task ReadAsync_PrimaryFailure_RemainsFirstWhenCursorCleanupAlsoFails(
        FailureAt failureAt
    )
    {
        // Arrange
        var rows = new Rows(failureAt);
        var query = new GraphNodeIndexQuery<int>("private-position",
            new GraphQueryOptions(),
            () =>
            {
                if (failureAt is FailureAt.Validation
                    && rows.Moves > 0)
                {
                    throw rows.Primary;
                }
            },
            (_, _) => rows);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in query
                .ReadAsync(TestContext.Current.CancellationToken)
                .WithCancellation(TestContext.Current.CancellationToken)
                .ConfigureAwait(false)) { }
        });

        // Assert
        var aggregate = Assert.IsType<AggregateException>(failure);
        Assert.Collection(aggregate.InnerExceptions,
            primary => Assert.Same(rows.Primary, primary),
            cleanup => Assert.Same(rows.Cleanup, cleanup));

        Assert.Equal(1, rows.Disposals);
    }

    private sealed class Rows : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private readonly FailureAt _failureAt;

        internal Rows(
            FailureAt failureAt
        )
        {
            _failureAt = failureAt;
        }

        internal Exception Primary { get; } = new InvalidOperationException("private-original-payload");
        internal Exception Cleanup { get; } = new IOException("private-cleanup-payload");
        internal int Moves { get; private set; }
        internal int Disposals { get; private set; }

        public IAsyncEnumerator<int> GetAsyncEnumerator(
            CancellationToken cancellationToken
        ) => this;

        public int Current => _failureAt is FailureAt.Current
            ? throw Primary
            : Moves;

        public ValueTask<bool> MoveNextAsync()
        {
            Moves++;

            return _failureAt is FailureAt.Move
                ? ValueTask.FromException<bool>(Primary)
                : ValueTask.FromResult(Moves <= 2);
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;

            return ValueTask.FromException(Cleanup);
        }
    }
}
