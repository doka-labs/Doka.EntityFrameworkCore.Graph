namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns invocation-local identity without serving as a durable public job handle.</summary>
internal sealed class GraphOnlineRebuildOperation
{
    // WHY: Ownership is opaque binary data, not a GUID codec. Thirty-two bytes share the already
    // qualified private digest transport and prevent a driver GUID interpretation of the token.
    internal GraphOnlineRebuildOperation(
        byte[]? token = null
    )
    {
        Token = token?.ToArray()
            ?? RandomNumberGenerator.GetBytes(32);
    }

    internal byte[] Token { get; }
    internal ulong Generation { get; set; }
    internal ulong PreviousGeneration { get; set; }
    internal GraphExecutionScope? Execution { get; init; }
    internal List<Exception>? PhaseFailures { get; set; }
    internal Exception? NativeFailure { get; set; }
    internal GraphFailureInfo? NativeFailureInfo { get; set; }
    internal DbTransaction? PhaseTransaction { get; set; }

    /// <summary>Refuses recovery against a still-owned or uninspectable actual Host transaction.</summary>
    internal bool HasUnfinishedPhaseTransaction
    {
        get
        {
            try
            {
                return PhaseTransaction?.Connection is not null;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }
}
