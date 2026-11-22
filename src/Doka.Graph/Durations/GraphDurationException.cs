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

/// <summary>Reports a classified duration contract failure without embedding host data in its message.</summary>
[PublicAPI]
public sealed class GraphDurationException : GraphException
{
    /// <summary>Creates a precise definition, coverage or projection failure.</summary>
    internal GraphDurationException(
        GraphDurationFailureReason durationReason
    ) : base(
        durationReason is GraphDurationFailureReason.NotRepresentable
            ? GraphErrorCode.ResultNotRepresentable
            : GraphErrorCode.InvalidData,
        MessageFor(durationReason))
    {
        DurationReason = durationReason;
    }

    /// <summary>Gets the precise duration failure independently of its human-readable message.</summary>
    public GraphDurationFailureReason DurationReason { get; }

    /// <summary>Keeps all duration messages and unknown-value validation under one authority.</summary>
    private static string MessageFor(
        GraphDurationFailureReason reason
    ) => reason switch
    {
        GraphDurationFailureReason.InvalidSection => "The duration section has no supported declared form.",
        GraphDurationFailureReason.InvalidRate => "The affine duration denominator must be positive.",
        GraphDurationFailureReason.NegativeDuration => "A defined graph duration cannot be negative.",
        GraphDurationFailureReason.ConflictingSections => "Overlapping sections prescribe different raw durations.",
        GraphDurationFailureReason.MissingDuration => "A required departure has no defined graph duration.",
        GraphDurationFailureReason.NonFifo => "The duration profile does not satisfy the requested FIFO guarantee.",
        GraphDurationFailureReason.NotRepresentable => "The exact duration cannot be represented as TimeSpan.",
        GraphDurationFailureReason.ConflictingSources => "Alternative graph duration sources are selected together.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
