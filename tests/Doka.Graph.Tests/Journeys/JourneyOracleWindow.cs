namespace Doka.Graph.Tests;

/// <summary>Describes one finite, half-open literal window without normalizing its position or width.</summary>
internal readonly record struct JourneyOracleWindow
{
    internal JourneyOracleWindow(
        long startInclusive,
        long endExclusive
    )
    {
        if (startInclusive >= endExclusive)
        {
            throw new ArgumentException("A literal oracle window must be positive.");
        }

        StartInclusive = startInclusive;
        EndExclusive = endExclusive;
    }

    internal long StartInclusive { get; }

    internal long EndExclusive { get; }
}
