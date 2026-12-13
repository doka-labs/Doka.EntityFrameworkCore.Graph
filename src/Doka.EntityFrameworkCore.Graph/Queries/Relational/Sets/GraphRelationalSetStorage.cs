namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies which private endpoints may need predecessor lookup during a delta.</summary>
internal enum GraphPairSnapshot
{
    None,
    Initial,
    Final,
}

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

    /// <summary>Reports a proven unique, non-reflexive destination per row of this live result.</summary>
    internal virtual bool HasUniqueDestinations => false;

    public abstract ValueTask DisposeAsync();

    internal abstract string Quote(
        string name
    );

    /// <summary>Returns the scope parameter references already bound by this storage owner.</summary>
    internal abstract IEnumerable<string> GraphValues();

    /// <summary>Projects the bound instance coordinates for full references as well as key-only selections.</summary>
    internal string ScopeColumnsSql() => string.Concat(
        GraphValues()
            .Select((value, index) =>
                $", {value} AS {Quote("G" + index.ToString(CultureInfo.InvariantCulture))}"));

    internal abstract string RelationSql(
        string address
    );

    /// <summary>Returns a native equality projection for comparing steps, never for publishing identities.</summary>
    internal virtual string ComparisonSql(
        string address
    ) => RelationSql(address);

    internal abstract IQueryable<Dictionary<string, object>> Root(
        string address
    );

    internal abstract IQueryable<Dictionary<string, object>> RootSql(
        string sql,
        GraphRelationalSetStorage? additional = null
    );

    /// <summary>Compares two trusted SQL operands in the native coordinate domain, including nulls.</summary>
    internal abstract string Match(
        string left,
        string right
    );

    /// <summary>Reports a private snapshot with a complete native lookup on both non-null endpoints.</summary>
    internal virtual bool HasPairLookup(
        string address
    ) => false;

    /// <summary>Chooses the join operator for one indexed direction of a protected recursive walk.</summary>
    internal virtual string SnapshotJoin(
        string address,
        bool reverse = false
    ) => "JOIN";

    /// <summary>Captures private directed pairs when the owner can omit the public edge row layout.</summary>
    internal virtual ValueTask<string?> TryCapturePairsAsync(
        GraphPairSnapshot snapshot,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        IReadOnlyList<string> pairs,
        string projection,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<string?>(null);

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

    /// <summary>Transfers a trusted projection on the same connection without a managed page buffer.</summary>
    internal abstract ValueTask<long> AppendSelectAsync(
        string target,
        IReadOnlyList<string> columns,
        string projection,
        CancellationToken cancellationToken,
        GraphRelationalSetStorage? additional = null,
        GraphRelationalSetStorage? second = null
    );

    /// <summary>Adds the owning scope, sequence and missing discriminator defaults to a native projection.</summary>
    protected string ProjectionSql(
        string target,
        IReadOnlyList<string> columns,
        string projection,
        long position,
        IEnumerable<string> prefix,
        Func<string, IEnumerable<string>> values,
        string[] payload
    )
    {
        var projected = columns
            .Select(name => $"dg_input.{Quote(name)}")
            .ToArray();

        var offset = position.ToString(CultureInfo.InvariantCulture);
        var sequence = $$"""
            ROW_NUMBER() OVER (ORDER BY {{string.Join(", ", projected)}}) + {{offset}}
            """;

        var selected = values(sequence)
            .Concat(projected)
            .Concat(Enumerable.Repeat("0", payload.Length - columns.Count));

        return $$"""
            INSERT INTO {{target}} ({{string.Join(", ", prefix.Concat(payload).Select(Quote))}})
            SELECT {{string.Join(", ", selected)}} FROM ({{projection}}) AS dg_input
            """;
    }

    /// <summary>Checks whether captured scalar steps can be reopened and closed recursively in this session.</summary>
    internal virtual Task<bool> CanCloseSnapshotAsync(
        string steps,
        CancellationToken cancellationToken
    ) => Task.FromResult(false);

    /// <summary>Attempts native cyclic pairs from qualified scalar seeds where a depth proof is available.</summary>
    internal virtual Task<bool> TryCloseSelectedAsync(
        long seedCount,
        bool singleAnchor,
        bool temporal,
        string seeds,
        string target,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    ) => Task.FromResult(false);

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
