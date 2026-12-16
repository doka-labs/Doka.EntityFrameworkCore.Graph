namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Links a verified journal installation to one graph and native transaction.</summary>
internal sealed partial class MySqlGraphJournalLease : IAsyncDisposable
{
    private readonly GraphSourceDescriptor _edge;
    private readonly MySqlGraphMutationScope _frame;
    private readonly GraphSourceDescriptor _node;

    private MySqlGraphJournalLease(
        MySqlGraphMutationScope frame,
        object graphKey,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        MySqlGraphJournalDefinition definition
    )
    {
        _frame = frame;
        GraphKey = graphKey;
        _node = node;
        _edge = edge;
        Definition = definition;
    }

    /// <summary>Gets the unconverted graph key bound by the exclusive instance read.</summary>
    internal object GraphKey { get; }

    internal bool Covers(
        GraphSourceDescriptor source
    ) => ReferenceEquals(source, _node) || ReferenceEquals(source, _edge);

    internal void Validate(
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(scope, _frame)
            || !(ReferenceEquals(scope.Journal, this) || ReferenceEquals(scope.SavedChanges, this)))
        {
            throw Invalid("The journal belongs to a different operation.");
        }

        scope.Lease.ValidateNativeTransaction();
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
