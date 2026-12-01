namespace Doka.EntityFrameworkCore.Graph;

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
