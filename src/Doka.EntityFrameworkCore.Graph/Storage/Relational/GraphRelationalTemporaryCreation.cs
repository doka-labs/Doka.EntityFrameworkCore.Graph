namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Records creation only after native acknowledgment under the actual operation's rollback marker.</summary>
internal readonly record struct GraphRelationalTemporaryCreation(
    GraphRelationalMutationBoundary? Boundary,
    bool InsideMarker
)
{
    internal static GraphRelationalTemporaryCreation Capture(
        GraphRelationalReadSession session
    )
    {
        var boundary = session.MutationBoundary;

        return new GraphRelationalTemporaryCreation(
            boundary,
            boundary is
            {
                MarkerCreated: true,
                HasQualifiedRollbackMarker: true,
                MarkerRolledBack: false,
                MarkerReleased: false,
            });
    }

    /// <summary>Recognizes only successful rollback of the exact marker that acknowledged this creation.</summary>
    internal bool WasRolledBack(
        GraphRelationalReadSession session,
        GraphRelationalWorkspaceDialect dialect
    ) =>
        dialect.CreationRollsBackWithSavepoint
        && InsideMarker
        && Boundary is { MarkerRolledBack: true }
        && ReferenceEquals(session.MutationBoundary, Boundary);
}
