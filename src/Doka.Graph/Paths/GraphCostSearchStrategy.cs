namespace Doka.Graph;

/// <summary>
/// Selects qualified operation-local comparison mechanisms without changing the public cost contract.
/// </summary>
[Flags]
internal enum GraphCostSearchStrategy
{
    Reference = 0,
    IntegratedRelevance = 1,
    Worklist = 2,
    CompactArithmetic = 4,
    IndexedFrontier = 8,
    Bidirectional = 16,
}
