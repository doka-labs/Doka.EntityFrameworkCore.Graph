namespace Doka.Graph;

/// <summary>Classifies duration definition, coverage and exact projection failures.</summary>
[PublicAPI]
public enum GraphDurationFailureReason
{
    /// <summary>A section is null or has an unsupported declared form.</summary>
    InvalidSection,

    /// <summary>An affine denominator is not strictly positive.</summary>
    InvalidRate,

    /// <summary>An actual constant or a defined raw duration is negative.</summary>
    NegativeDuration,

    /// <summary>Overlapping sections prescribe different exact raw values.</summary>
    ConflictingSections,

    /// <summary>A requested or available departure has no defined duration.</summary>
    MissingDuration,

    /// <summary>An explicitly requested FIFO guarantee does not hold.</summary>
    NonFifo,

    /// <summary>An exact computed duration cannot be projected to TimeSpan without loss.</summary>
    NotRepresentable,

    /// <summary>Alternative duration authorities were selected together, even if their values agree.</summary>
    ConflictingSources,
}
