using System.Collections;

namespace Doka.Graph;

/// <summary>Owns a complete timed witness independently of source buffers, labels and later queries.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
public sealed class GraphJourney<TGraphKey, TNodeKey, TEdgeKey>
    : IReadOnlyList<GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>[] _steps;

    /// <summary>Takes ownership of a reserved reconstructed array; canonical identity stays source-owned.</summary>
    internal GraphJourney(
        NodeReference<TGraphKey, TNodeKey> start,
        DateTime referenceTimeUtc,
        GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>[] steps
    )
    {
        ArgumentNullException.ThrowIfNull(steps);

        if (referenceTimeUtc.Kind is not DateTimeKind.Utc)
        {
            throw new ArgumentException("The computed reference instant must be UTC.", nameof(referenceTimeUtc));
        }

        long wait = 0;

        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];

            if ((index == 0 && (step.DepartureUtc < referenceTimeUtc || step.Waiting != TimeSpan.Zero))
                || (index != 0 && step.VisitArrivalUtc != steps[index - 1].ArrivalUtc))
            {
                throw new ArgumentException("The reconstructed journey has inconsistent visit times.", nameof(steps));
            }

            wait = checked(wait + step.Waiting.Ticks);
        }

        Start = start;
        ReferenceTimeUtc = referenceTimeUtc;
        _steps = steps;
        TotalWaiting = TimeSpan.FromTicks(wait);
    }

    /// <summary>Gets the canonical start, also the end of a zero-edge journey.</summary>
    public NodeReference<TGraphKey, TNodeKey> Start { get; }

    /// <summary>Gets the canonical final node.</summary>
    public NodeReference<TGraphKey, TNodeKey> End => Count == 0
        ? Start
        : _steps[^1].To;

    /// <summary>Gets readiness and the zero-edge arrival reference.</summary>
    public DateTime ReferenceTimeUtc { get; }

    /// <summary>Gets the first actual departure, or null when there is no traversal.</summary>
    public DateTime? FirstDepartureUtc => Count == 0
        ? null
        : _steps[0].DepartureUtc;

    /// <summary>Gets final arrival, or the reference instant for zero edges.</summary>
    public DateTime ArrivalUtc => Count == 0
        ? ReferenceTimeUtc
        : _steps[^1].ArrivalUtc;

    /// <summary>Gets actual elapsed journey duration, excluding initial delay.</summary>
    public TimeSpan Duration => FirstDepartureUtc is { } first
        ? ArrivalUtc - first
        : TimeSpan.Zero;

    /// <summary>Gets initial delay, which is neither intermediate waiting nor fastest duration.</summary>
    public TimeSpan InitialDelay => FirstDepartureUtc is { } first
        ? first - ReferenceTimeUtc
        : TimeSpan.Zero;

    /// <summary>Gets cumulative intermediate waiting without resetting it on a source revisit.</summary>
    public TimeSpan TotalWaiting { get; }

    /// <summary>Gets a borrowed read-only view of this result's stable storage.</summary>
    public ReadOnlySpan<GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>> Steps => _steps;

    /// <summary>Gets original edge count, including repeated traversals.</summary>
    public int Count => _steps.Length;

    /// <summary>Gets an independently owned timed step.</summary>
    public GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey> this[
        int index
    ] => _steps[index];

    /// <inheritdoc />
    public IEnumerator<GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>> GetEnumerator()
        => ((IEnumerable<GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>>)_steps).GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => _steps.GetEnumerator();

    internal void Discard() => Array.Clear(_steps);
}
