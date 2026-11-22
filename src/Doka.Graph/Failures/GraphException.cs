namespace Doka.Graph;

/// <summary>Reports a classified graph-owned failure without wrapping native provider errors or cancellation.</summary>
/// <remarks>Ordinary no-route results and idempotent mutation outcomes are not graph failures.</remarks>
[PublicAPI]
public class GraphException : InvalidOperationException
{
    /// <summary>Creates a graph failure with a stable code and an optional original cause.</summary>
    /// <param name="code">The graph-owned failure classification.</param>
    /// <param name="message">A diagnostic explanation that does not need to contain graph keys or payloads.</param>
    /// <param name="innerException">An optional original cause; native failures are not routinely wrapped.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code" /> is unknown.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is null.</exception>
    public GraphException(
        GraphErrorCode code,
        string message,
        Exception? innerException = null
    ) : base(message, innerException)
    {
        if (!Enum.IsDefined(code))
        {
            throw new ArgumentOutOfRangeException(nameof(code));
        }

        ArgumentNullException.ThrowIfNull(message);
        Code = code;
    }

    /// <summary>Gets the machine-readable classification of this graph-owned failure.</summary>
    public GraphErrorCode Code { get; }
}
