namespace Doka.Graph.Tests;

internal static partial class GraphJourneyOracle
{
    private static bool Covered(
        IReadOnlyList<JourneyOracleWindow>? windows,
        BigInteger start,
        BigInteger endExclusive
    )
    {
        if (windows is null)
        {
            return true;
        }

        var reached = start;

        while (reached < endExclusive)
        {
            var previous = reached;

            // WHY: Scan the indexed windows repeatedly as the independently computed coverage boundary advances.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < windows.Count; index++)
            {
                var window = windows[index];

                if (window.StartInclusive <= previous
                    && window.EndExclusive > reached)
                {
                    reached = window.EndExclusive;
                }
            }

            if (reached == previous)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct State(
        string Node,
        BigInteger Arrival,
        long? FirstDeparture,
        BigInteger TotalWait
    );

    private sealed record Candidate(
        State State,
        JourneyOracleStep[] Steps
    );

    private sealed class StateComparer : IEqualityComparer<State>
    {
        private readonly IEqualityComparer<string> _comparer;

        public StateComparer(
            IEqualityComparer<string> comparer
        )
        {
            _comparer = comparer;
        }

        public bool Equals(
            State left,
            State right
        ) => _comparer.Equals(left.Node, right.Node)
            && left.Arrival == right.Arrival
            && left.FirstDeparture == right.FirstDeparture
            && left.TotalWait == right.TotalWait;

        public int GetHashCode(
            State value
        ) => HashCode.Combine(
            _comparer.GetHashCode(value.Node),
            value.Arrival,
            value.FirstDeparture,
            value.TotalWait);
    }
}
