namespace Doka.Graph;

/// <summary>Names actual wide values; magnitude is signed encoded bytes, not unique CLR backing bytes.</summary>
internal enum GraphObservationNumeric
{
    PriorityPrimary,
    TemporalBound,
    DurationOrigin,
    DurationCoefficient,
    InverseIntermediate,
    BoundaryPrimary,
    Count,
}
