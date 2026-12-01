namespace Doka.Graph.Testing;

// WHY: It releases arranged resources that may offer only DisposeAsync; a synchronous Dispose could only block on them.
/// <summary>Owns the resources a test's Arrange phase creates until the test ends.</summary>
/// <remarks>
/// Arrange helpers register each resource as they create it, so a failing Arrange still releases everything already
/// created. Release runs in reverse creation order, as nested using declarations would, and every resource is
/// released even when an earlier release fails; the first failure is rethrown.
/// </remarks>
internal sealed class GraphTestResources : IAsyncDisposable
{
    private readonly Stack<Func<ValueTask>> _releases = [];

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ExceptionDispatchInfo? first = null;

        while (_releases.TryPop(out var release))
        {
            try
            {
                await release();
            }
            catch (Exception failure)
            {
                first ??= ExceptionDispatchInfo.Capture(failure);
            }
        }

        first?.Throw();
    }

    /// <summary>Takes ownership of an asynchronously disposed resource.</summary>
    internal T Own<T>(
        T resource
    )
        where T : IAsyncDisposable
    {
        _releases.Push(resource.DisposeAsync);

        return resource;
    }

    /// <summary>Takes ownership of a synchronously disposed resource.</summary>
    internal T OwnSynchronous<T>(
        T resource
    )
        where T : IDisposable
    {
        _releases.Push(() =>
        {
            resource.Dispose();

            return ValueTask.CompletedTask;
        });

        return resource;
    }
}
