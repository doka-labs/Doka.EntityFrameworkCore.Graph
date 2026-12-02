namespace Doka.Graph;

/// <summary>Owns a nonempty inclusive integer departure interval on the native tick axis.</summary>
internal readonly record struct GraphJourneyTickInterval(
    long First,
    long Last
)
{
    internal bool Contains(
        long value
    ) => value >= First && value <= Last;
}
