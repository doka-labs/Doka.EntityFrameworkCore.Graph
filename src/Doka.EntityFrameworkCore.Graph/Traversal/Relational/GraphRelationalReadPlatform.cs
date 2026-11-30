namespace Doka.EntityFrameworkCore.Graph;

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

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns provider read resources while borrowing the Host context and read transaction.</summary>
internal abstract class GraphRelationalReadSession : IAsyncDisposable
{
    /// <summary>Gets the writer's mutation boundary when this read session is borrowed by a mutation.</summary>
    internal GraphRelationalMutationBoundary? MutationBoundary { get; private set; }

    /// <summary>Gets the borrowed context whose model and native session were validated at acquisition.</summary>
    internal abstract DbContext Context { get; }

    /// <summary>Gets the single operation whose budgets and native read view this owner serves.</summary>
    internal abstract GraphExecutionScope Execution { get; }

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>Binds one real writer boundary without allowing another scope to replace its DDL evidence.</summary>
    internal void BindMutationBoundary(
        GraphRelationalMutationBoundary boundary
    )
    {
        ArgumentNullException.ThrowIfNull(boundary);

        if (MutationBoundary is { } previous
            && !ReferenceEquals(previous, boundary))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native read session already belongs to another mutation boundary.");
        }

        MutationBoundary = boundary;
    }

    /// <summary>Rejects changed native ownership, another execution, cancellation and expired budgets.</summary>
    internal abstract void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );

    /// <summary>Validates captured native ownership during cleanup without an expired search budget.</summary>
    internal abstract void ValidateCleanup(
        CancellationToken cancellationToken
    );

    /// <summary>Captures the actual native coordinate domain for a same-session database workspace.</summary>
    internal abstract ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor component,
        CancellationToken cancellationToken,
        IProperty? installedColumn = null
    );

    /// <summary>Qualifies the native read view for the actual mapped populations consumed by this operation.</summary>
    internal abstract ValueTask RequireReadViewAsync(
        IReadOnlyList<IEntityType> consumedEntities,
        CancellationToken cancellationToken
    );
}
