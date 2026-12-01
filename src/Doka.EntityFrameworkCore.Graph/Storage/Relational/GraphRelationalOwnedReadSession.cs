namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares lifetime delegation while native providers retain read-view qualification.</summary>
internal abstract class GraphRelationalOwnedReadSession
    : GraphRelationalCoordinateReadSession
{
    protected GraphRelationalOwnedReadSession(
        GraphRelationalSessionLease lease
    )
    {
        Lease = lease;
    }

    protected GraphRelationalSessionLease Lease { get; }

    /// <summary>Shares this actual operation lease with admitted native mutation and workspace owners.</summary>
    internal GraphRelationalSessionLease SessionLease => Lease;

    internal override DbContext Context => Lease.Context;
    internal override GraphExecutionScope Execution => Lease.Execution;

    internal override void ValidateCleanup(
        CancellationToken cancellationToken
    ) => Lease.ValidateCleanup(cancellationToken);

    internal override void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => Lease.Validate(execution, cancellationToken);

    /// <inheritdoc />
    public override ValueTask DisposeAsync() => Lease.DisposeAsync();
}
