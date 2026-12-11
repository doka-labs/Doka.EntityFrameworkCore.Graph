namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
/// <summary>Supplies physical lifetime retirement without owning locks or the Host transaction.</summary>
internal interface IGraphAdjacencyRetirementRows
{
    /// <summary>Restricts retirement to roles present in the captured mapping.</summary>
    bool HasRole(
        GraphAdjacencyTableRole role
    );

    /// <summary>Withdraws actual nullable generation references before mutually referenced rows.</summary>
    ValueTask<GraphAdjacencyFenceEvidence> WithdrawScopeFencesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Uses a qualified set-based physical clear when it covers every derived role in this scope.</summary>
    ValueTask<bool> TryClearDerivedRowsAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Deletes one role within the backend's already protected scope and evidence rules.</summary>
    ValueTask<GraphAdjacencyDeleteEvidence> DeleteRoleAsync(
        GraphAdjacencyTableRole role,
        bool observeAbsence,
        CancellationToken cancellationToken
    );

    Exception Failure(
        string message
    );
}
