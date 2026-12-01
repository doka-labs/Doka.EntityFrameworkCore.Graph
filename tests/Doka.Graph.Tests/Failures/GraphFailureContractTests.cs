namespace Doka.Graph.Tests;

/// <summary>Checks shared failure categories and immutable completed-boundary metadata.</summary>
public sealed partial class GraphFailureContractTests
{
    private static void ThrowCancellation(
        CancellationTokenSource cancellation
    ) => cancellation.Token.ThrowIfCancellationRequested();

    /// <summary>Supplies a provider-shaped original without adding a provider dependency to Core tests.</summary>
    private sealed class ProbeProviderException : DbException
    {
        internal ProbeProviderException() : base("Native provider marker.") { }
    }
}
