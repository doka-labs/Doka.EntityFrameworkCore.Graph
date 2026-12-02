namespace Doka.Graph;

/// <summary>Keeps true source provenance separate from the native interval its coverage actually proves.</summary>
internal readonly record struct GraphJourneyWindowEvidence(
    GraphJourneyTemporalRange Domain,
    GraphTickRange Known
);
