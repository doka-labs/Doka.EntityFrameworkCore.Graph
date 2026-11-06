namespace Doka.EntityFrameworkCore.Graph;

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

    internal abstract ValueTask AppendAsync(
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
    internal abstract ValueTask MergeDirectAsync(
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

    internal abstract ValueTask ClearAsync(
        string address,
        long count,
        CancellationToken cancellationToken
    );

    internal abstract void Publish();
}
