namespace Doka.Graph.Samples;

/// <summary>Serializes console cancellation with disposal and safely ignores dispatched late callbacks.</summary>
internal sealed class SampleCancellation : IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _source = new();
    private bool _disposed;

    /// <summary>Captures the token once, before the owner can be published to console callbacks.</summary>
    internal SampleCancellation()
    {
        Token = _source.Token;
    }

    /// <summary>Gets the stable token independently of the source's eventual disposal.</summary>
    internal CancellationToken Token { get; }

    /// <summary>Reads the stable token state independently of eventual source disposal.</summary>

    // WHY: The consumer tests compile this shared file and read the state after disposal.
    // ReSharper disable once UnusedMember.Global
    internal bool IsCancellationRequested => Token.IsCancellationRequested;

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _source.Dispose();
        }
    }

    /// <summary>Preserves console interception while routing the request through the synchronized owner.</summary>

    // WHY: SampleApplication subscribes this method to Console.CancelKeyPress as a ConsoleCancelEventHandler,
    // which also fixes the unused sender parameter.
    // ReSharper disable once UnusedMember.Global
    internal void Cancel(

        // WHY: Console.CancelKeyPress supplies the sender, which this cancel handler does not need.
        // ReSharper disable once UnusedParameter.Global
        object? sender,
        ConsoleCancelEventArgs signal
    )
    {
        signal.Cancel = true;
        Cancel();
    }

    /// <summary>Requests cancellation only while the owned source remains live.</summary>
    internal void Cancel()
    {
        lock (_gate)
        {
            // WHY: Unsubscription cannot revoke a callback already dispatched by Console.CancelKeyPress.
            if (_disposed)
            {
                return;
            }

            _source.Cancel();
        }
    }
}
