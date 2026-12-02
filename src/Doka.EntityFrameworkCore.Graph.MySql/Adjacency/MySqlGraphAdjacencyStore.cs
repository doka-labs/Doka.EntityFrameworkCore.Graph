namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Maintains actual derived relationships inside an already protected original mutation.</summary>
/// <remarks>
/// Originals must already exist for insertion and must still exist for removal. This component neither
/// writes Host originals nor grants coverage, activates a generation or owns the Host transaction.
/// </remarks>
internal static partial class MySqlGraphAdjacencyStore
{
    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
