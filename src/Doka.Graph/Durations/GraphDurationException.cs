namespace Doka.Graph;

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
