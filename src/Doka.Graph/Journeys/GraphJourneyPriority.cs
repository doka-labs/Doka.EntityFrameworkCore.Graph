namespace Doka.Graph;

/// <summary>Orders exact lifted costs, including unprojectable boundary lower bounds.</summary>
internal readonly record struct GraphJourneyPriority(
    BigInteger Primary,
    long Hops
)
    : IComparable<GraphJourneyPriority>
{
    /// <inheritdoc />
    public int CompareTo(
        GraphJourneyPriority other
    )
    {
        var primary = Primary.CompareTo(other.Primary);

        return primary != 0
            ? primary
            : Hops.CompareTo(other.Hops);
    }
}
