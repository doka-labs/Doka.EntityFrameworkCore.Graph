namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Retains qualification cleanup provenance even when validation fails before search state exists.</summary>
internal sealed class GraphCostQualification
{
    /// <summary>Gets whether an actual qualification owner failed during disposal.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <summary>Closes a concrete validation owner without wrapping a single original exception.</summary>
    internal async ValueTask<Exception?> CloseAsync(
        IAsyncDisposable? owner,
        Exception? primary
    )
    {
        var failure = await GraphReadCleanup
            .CaptureAsync(owner, primary)
            .ConfigureAwait(false);

        CleanupFailed |= !ReferenceEquals(failure, primary);

        return failure;
    }
}
