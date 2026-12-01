namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names evidence established under the backend's qualified physical write boundary.</summary>
internal enum GraphAdjacencyEffectProof
{
    Unproven,
    ExactProtectedStatement,
    ExhaustedProtectedRows,
    Readback,
}
