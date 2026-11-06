namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns the database frontier and distinct visited identities for one structural answer.</summary>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
internal abstract class GraphWorkset<TNodeKey> : IAsyncDisposable
    where TNodeKey : notnull
{
    /// <summary>Releases every owned database object or operation row before the session lease ends.</summary>
    public abstract ValueTask DisposeAsync();

    /// <summary>Seeds one admitted, already resolved stored canonical node.</summary>
    internal abstract ValueTask SeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    );

    /// <summary>Returns a bounded closed-reader portion, or null after the entire Current role is consumed.</summary>
    internal abstract ValueTask<GraphWorksetPortion<TNodeKey>?> ReadCurrentAsync(
        int maximum,
        CancellationToken cancellationToken
    );

    /// <summary>Reserves and records a previously unvisited identity in both Visited and Next.</summary>
    internal abstract ValueTask<bool> AddNextAsync(
        TNodeKey key,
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

/// <summary>Retains only one bounded Current portion; consumers keep it until its candidates finish.</summary>
internal sealed class GraphWorksetPortion<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    private Action? _release;

    internal GraphWorksetPortion(
        IReadOnlyList<TNodeKey> nodes,
        long firstSequence,
        long lastSequence,
        Action release
    )
    {
        Nodes = nodes;
        FirstSequence = firstSequence;
        LastSequence = lastSequence;
        _release = release;
    }

    internal IReadOnlyList<TNodeKey> Nodes { get; }
    internal long FirstSequence { get; }
    internal long LastSequence { get; }

    public void Dispose()
    {
        var release = _release;
        _release = null;
        release?.Invoke();
    }
}
