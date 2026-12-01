namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
    internal abstract Task RequireReadViewAsync(
        IReadOnlyList<IEntityType> consumedEntities,
        CancellationToken cancellationToken
    );
}
