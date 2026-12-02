namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns the database frontier and distinct visited identities for one structural answer.</summary>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
internal abstract class GraphWorkset<TNodeKey> : IAsyncDisposable
    where TNodeKey : notnull
{
    /// <summary>Releases every owned database object or operation row before the session lease ends.</summary>
    public abstract ValueTask DisposeAsync();

    /// <summary>Seeds one admitted, already resolved stored canonical node.</summary>
    internal abstract Task SeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    );

    /// <summary>Returns a bounded closed-reader portion, or null after the entire Current role is consumed.</summary>
    internal abstract ValueTask<GraphWorksetPortion<TNodeKey>?> ReadCurrentAsync(
        int maximum,
        CancellationToken cancellationToken
    );

    /// <summary>Records a bounded input using native equality and returns the actual newly visited row count.</summary>
    internal abstract ValueTask<long> AddNextBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    );

    /// <summary>Deletes the consumed Current role and exchanges the role bindings without DDL.</summary>
    internal abstract ValueTask<bool> AdvanceAsync(
        CancellationToken cancellationToken
    );
}
