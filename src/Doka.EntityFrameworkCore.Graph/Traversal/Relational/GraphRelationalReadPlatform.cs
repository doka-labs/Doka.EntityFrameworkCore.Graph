namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Supplies native session and canonical-value facts to the shared bounded EF reader.</summary>
/// <remarks>Database alias resolution belongs to SQL; the comparer consumes only stored canonical values.</remarks>
internal abstract class GraphRelationalReadPlatform
{
    /// <summary>Gets native temporary workspace syntax for this same qualified provider.</summary>
    internal abstract GraphRelationalWorkspaceDialect WorkspaceDialect { get; }

    /// <summary>Acquires a compatible native read view without owning the Host context or transaction.</summary>
    internal abstract ValueTask<GraphRelationalReadSession> OpenSessionAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Constrains a native ordered population after the complete preceding physical key.</summary>
    /// <remarks>Preserves native type ordering, collation and NULL rules without inferring CLR key order.</remarks>
    internal abstract IQueryable SeekAfter(
        DbContext context,
        IQueryable root,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> last
    );

    /// <summary>Compares detached canonical stored coordinates using their qualified mapped representations.</summary>
    internal abstract IEqualityComparer<T> CanonicalComparer<T>(
        GraphKeyDescriptor key
    )
        where T : notnull;
}
