namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns native finite result roles consumed by the shared set producer.</summary>
internal abstract class GraphRelationalSetStorage : IAsyncDisposable
{
    internal abstract IEntityType Metadata { get; }
    internal abstract IReadOnlySet<Expression> KnownRoots { get; }
    public abstract ValueTask DisposeAsync();

    internal abstract string Quote(
        string name
    );

    internal abstract string RelationSql(
        string address
    );

    internal abstract IQueryable<Dictionary<string, object>> Root(
        string address
    );

    internal abstract IQueryable<Dictionary<string, object>> RootSql(
        string sql
    );

    internal abstract ValueTask<string> CreateAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Creates one existing role with only the complete native lookup tuples its consumer uses.</summary>
    internal virtual ValueTask<string> CreateLookupAsync(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        CancellationToken cancellationToken
    ) => CreateAsync(cancellationToken);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal abstract Task AppendAsync(
        string address,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    );

    internal abstract ValueTask<long> CompactAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        long maximum,
        CancellationToken cancellationToken,
        string? except = null,
        bool limitOrigins = false
    );

    /// <summary>Preserves direct discoveries for native identities already present in the target role.</summary>
    internal abstract Task MergeDirectAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        CancellationToken cancellationToken
    );

    internal abstract ValueTask<long> CopyAsync(
        string source,
        string target,
        IReadOnlyList<string> columns,
        long count,
        CancellationToken cancellationToken
    );

    internal abstract Task ClearAsync(
        string address,
        long count,
        CancellationToken cancellationToken
    );

    internal abstract void Publish();
}
