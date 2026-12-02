namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies already qualified generations by the maintenance they may consume.</summary>
internal enum GraphAdjacencyGenerationParticipation
{
    /// <summary>Coverage requires every participating before contribution.</summary>
    Complete,

    /// <summary>The current owned online target can still lack uncopied contributions.</summary>
    Partial,

    /// <summary>Inactive cleanup storage may only lose contributions.</summary>
    Retiring,
}
