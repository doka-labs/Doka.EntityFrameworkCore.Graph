namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks that framework base completion cannot replay owned reader cleanup or injected faults.</summary>
public sealed class ForwardingReaderLifetimeTests
{
    /// <summary>Completes async disposal once while preserving an independently injected cleanup failure.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeAsync_AsyncDisposal_DoesNotReenterSynchronousOrCloseHooks(
        bool fails
    )
    {
        // Arrange
        using var table = new DataTable();
        table.Columns.Add("Value", typeof(int));
        var native = table.CreateDataReader();
        var expected = fails
            ? new InvalidOperationException("Owned async cleanup failure.")
            : null;

        var reader = new DisposalProbe(native, expected);

        // Act
        var error = await Record.ExceptionAsync(() => reader
            .DisposeAsync()
            .AsTask());

        // Assert
        Assert.Same(expected, error);
        Assert.Equal(1, reader.AsyncDisposals);
        Assert.Equal(0, reader.SyncDisposals);
        Assert.Equal(0, reader.Closes);
        Assert.True(native.IsClosed);
    }

    /// <summary>Completes synchronous disposal once without dispatching the fixture's close fault path.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForwardingReaderLifetime_SynchronousDisposal_DoesNotReplayTheCloseHook(
        bool fails
    )
    {
        // Arrange
        using var table = new DataTable();
        table.Columns.Add("Value", typeof(int));
        var native = table.CreateDataReader();
        var expected = fails
            ? new InvalidOperationException("Owned synchronous cleanup failure.")
            : null;

        var reader = new DisposalProbe(native, expected);

        // Act
        var error = Record.Exception(reader.Dispose);

        // Assert
        Assert.Same(expected, error);
        Assert.Equal(1, reader.SyncDisposals);
        Assert.Equal(0, reader.AsyncDisposals);
        Assert.Equal(0, reader.Closes);
        Assert.True(native.IsClosed);
    }

    private sealed class DisposalProbe : ForwardingDbDataReader
    {
        private readonly Exception? _failure;

        public DisposalProbe(
            DbDataReader inner,
            Exception? failure
        )
            : base(inner)
        {
            _failure = failure;
        }

        internal int AsyncDisposals { get; private set; }
        internal int SyncDisposals { get; private set; }
        internal int Closes { get; private set; }

        protected override void CloseReader()
        {
            Closes++;
            Inner.Close();
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                SyncDisposals++;
                Inner.Dispose();
                ThrowFailure();
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            AsyncDisposals++;
            await Inner.DisposeAsync();
            ThrowFailure();
        }

        private void ThrowFailure()
        {
            if (_failure is not null)
            {
                throw _failure;
            }
        }
    }
}
