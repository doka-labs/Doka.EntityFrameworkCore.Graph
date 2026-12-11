namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Closes borrowed native result readers before their handing callback releases the frame.</summary>
internal sealed class GraphEffectLifetime
{
    // WHY: A tracked operation and the closing drain both await the same task; their continuations can run on
    // different threads and register or remove readers at the same time.
    private readonly Lock _gate = new();
    private readonly List<IAsyncDisposable> _readers = [];
    private bool _closed;

    /// <summary>Gets whether the handing callback has released its borrowed effects.</summary>
    internal bool IsClosed => _closed;

    internal IAsyncEnumerator<T> Own<T>(
        IAsyncEnumerator<T> reader
    )
    {
        ObjectDisposedException.ThrowIf(_closed, this);

        var owner = new Reader<T>(this, reader);
        Register(owner);

        return owner;
    }

    /// <summary>Drains the registered operation before cancellation can discard its completed result.</summary>
    internal async Task<T> TrackAsync<T>(
        Task<T> operation,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var pending = new Pending<T>(operation);
        Register(pending);

        try
        {
            // WHY: The task already started before registration. Canceling this wait would let
            // native work outlive the handing scope; its own failure also has priority over cancellation.
            var result = await operation.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            return result;
        }
        finally
        {
            Unregister(pending);
        }
    }

    internal async Task CloseAsync()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        Exception? failure = null;

        while (TryPeekLast(out var reader))
        {
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            Unregister(reader);
        }

        GraphReadCleanup.Throw(failure);
    }

    private void Register(
        IAsyncDisposable reader
    )
    {
        lock (_gate)
        {
            _readers.Add(reader);
        }
    }

    private void Unregister(
        IAsyncDisposable reader
    )
    {
        lock (_gate)
        {
            _readers.Remove(reader);
        }
    }

    private bool TryPeekLast(
        [NotNullWhen(true)] out IAsyncDisposable? reader
    )
    {
        lock (_gate)
        {
            reader = _readers.Count == 0
                ? null
                : _readers[^1];

            return reader is not null;
        }
    }

    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    private sealed class Pending<T> : IAsyncDisposable
    {
        private readonly Task<T> _operation;

        public Pending(
            Task<T> operation
        )
        {
            _operation = operation;
        }

        public async ValueTask DisposeAsync() => await _operation.ConfigureAwait(false);
    }

    // WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
    // keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
    // offers only DisposeAsync.
    private sealed class Reader<T> : IAsyncEnumerator<T>
    {
        private readonly GraphEffectLifetime _lifetime;
        private readonly IAsyncEnumerator<T> _reader;
        private Task? _disposal;

        private Task<bool>? _pending;

        public Reader(
            GraphEffectLifetime lifetime,
            IAsyncEnumerator<T> reader
        )
        {
            _lifetime = lifetime;
            _reader = reader;
        }

        public T Current => _reader.Current;

        public ValueTask<bool> MoveNextAsync()
        {
            ObjectDisposedException.ThrowIf(_disposal is not null || _lifetime._closed, this);

            if (_pending is { IsCompleted: false })
            {
                throw new InvalidOperationException("Await the current effect read before requesting another row.");
            }

            _pending = _reader
                .MoveNextAsync()
                .AsTask();

            return new ValueTask<bool>(_pending);
        }

        public ValueTask DisposeAsync() => new(_disposal ??= DisposeCoreAsync());

        private async Task DisposeCoreAsync()
        {
            Exception? failure = null;

            try
            {
                if (_pending is { } pending)
                {
                    await pending.ConfigureAwait(false);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            try
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(_reader, failure)
                    .ConfigureAwait(false);
            }
            finally
            {
                _lifetime.Unregister(this);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
