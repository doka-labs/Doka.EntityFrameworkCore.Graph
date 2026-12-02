namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Adapts the existing native session and its exact writer borrowing contract.</summary>
internal sealed partial class MySqlGraphNodeIndexReadSession : GraphRelationalCoordinateReadSession
{
    private readonly IDisposable _preparation;
    private readonly MySqlGraphSession _session;

    private MySqlGraphNodeIndexReadSession(
        MySqlGraphSession session,
        MySqlGraphMutationScope? scope
    )
    {
        _session = session;
        _preparation = session.ReadScope.Lease.ObserveNodeIndexReads(session.Execution);

        if (scope is not null)
        {
            BindMutationBoundary(scope.Boundary);
        }
    }

    internal override DbContext Context => _session.Context;
    internal override GraphExecutionScope Execution => _session.Execution;

    /// <summary>Borrows only an already established native protection and its exact session lease.</summary>
    internal static async ValueTask<GraphRelationalReadSession> BorrowAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);

        if (!scope.Boundary.ProtectionEstablished)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A borrowed index reader requires the actual native mutation protection.");
        }

        var session = await MySqlGraphSession
            .BorrowAsync(scope, binding, cancellationToken)
            .ConfigureAwait(false);

        return new MySqlGraphNodeIndexReadSession(session, scope);
    }

    /// <summary>Opens the existing native read owner without creating or committing a Host transaction.</summary>
    internal static async ValueTask<GraphRelationalReadSession> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await MySqlGraphSession
            .OpenAsync(
                binding,
                execution,
                requireConsistentView: true,
                cancellationToken)
            .ConfigureAwait(false);

        return new MySqlGraphNodeIndexReadSession(session, null);
    }

    // WHY: The existing session knows whether it owns the lease or borrows the actual native writer.
    public override ValueTask DisposeAsync()
    {
        _preparation.Dispose();

        return _session.DisposeAsync();
    }

    internal override void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        if (!ReferenceEquals(execution, Execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A borrowed index reader cannot change its original execution owner.");
        }

        _session.Validate(cancellationToken);
    }

    internal override void ValidateCleanup(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        _session.ReadScope.Lease.ValidateCleanupIdentity();
    }

    internal override async Task RequireReadViewAsync(
        IReadOnlyList<IEntityType> consumedEntities,
        CancellationToken cancellationToken
    )
    {
        Validate(Execution, cancellationToken);

        // WHY: Resolve the finite mapped physical closure once through its existing metadata cache.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < consumedEntities.Count; index++)
        {
            _ = GraphRelationalMutationPhysicalSources.Get(_session.Descriptor, consumedEntities[index]);
        }

        await _session
            .RuntimeFacts
            .EnsureTransactionalAsync(_session, consumedEntities, cancellationToken)
            .ConfigureAwait(false);

        Validate(Execution, cancellationToken);
    }
}
