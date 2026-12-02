namespace Doka.Graph;

/// <summary>Preserves an explicit cost comparison selection on the actual native operation.</summary>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Gets independently composable exact weighted comparison mechanisms.</summary>
    internal GraphCostSearchStrategy CostStrategy { get; init; }

    /// <summary>Binds an optional operation-local comparison collector to real native weighted execution.</summary>
    internal GraphCostDiagnostics? CostDiagnostics { get; init; }
}
