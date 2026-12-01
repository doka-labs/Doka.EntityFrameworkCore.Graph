namespace Doka.Graph;

/// <summary>Retains call-local comparison selections without introducing public strategy switches.</summary>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Gets explicitly selected mutation comparison paths for diagnostic consumers.</summary>
    internal GraphMutationComparisonOptions? MutationComparison { get; init; }
}
