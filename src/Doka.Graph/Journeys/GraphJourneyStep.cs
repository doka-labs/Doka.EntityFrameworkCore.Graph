namespace Doka.Graph;

/// <summary>Owns one original traversal and its exact current-visit, departure and arrival times.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
[PublicAPI]
public readonly struct GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphJourneyStep(
        GraphStep<TGraphKey, TNodeKey, TEdgeKey> traversal,
        DateTime visitArrivalUtc,
        DateTime departureUtc,
        DateTime arrivalUtc
    )
    {
        if (visitArrivalUtc.Kind is not DateTimeKind.Utc
            || departureUtc.Kind is not DateTimeKind.Utc
            || arrivalUtc.Kind is not DateTimeKind.Utc
            || departureUtc < visitArrivalUtc
            || arrivalUtc < departureUtc)
        {
            throw new ArgumentException("A timed step requires ordered computed UTC instants.");
        }

        Traversal = traversal;
        VisitArrivalUtc = visitArrivalUtc;
        DepartureUtc = departureUtc;
        ArrivalUtc = arrivalUtc;
    }

    /// <summary>Gets the original typed structural traversal and its stored orientation.</summary>
    public GraphStep<TGraphKey, TNodeKey, TEdgeKey> Traversal { get; }

    /// <summary>Gets the departing canonical node.</summary>
    public NodeReference<TGraphKey, TNodeKey> From => Traversal.From;

    /// <summary>Gets the arriving canonical node.</summary>
    public NodeReference<TGraphKey, TNodeKey> To => Traversal.To;

    /// <summary>Gets the original edge identity and stored endpoints.</summary>
    public EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge => Traversal.Edge;

    /// <summary>Gets whether this traversal opposes the original stored endpoint order.</summary>
    public bool IsReversed => Traversal.IsReversed;

    /// <summary>Gets this visit's arrival; the first step uses its departure to exclude initial delay.</summary>
    public DateTime VisitArrivalUtc { get; }

    /// <summary>Gets the actual edge departure.</summary>
    public DateTime DepartureUtc { get; }

    /// <summary>Gets the actual edge arrival after one duration ceiling.</summary>
    public DateTime ArrivalUtc { get; }

    /// <summary>Gets waiting during this intermediate visit, or zero for the first actual departure.</summary>
    public TimeSpan Waiting => DepartureUtc - VisitArrivalUtc;

    /// <summary>Gets the effective traversal duration.</summary>
    public TimeSpan Duration => ArrivalUtc - DepartureUtc;
}
