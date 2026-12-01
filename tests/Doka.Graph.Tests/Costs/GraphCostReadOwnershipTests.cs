namespace Doka.Graph.Tests;

public sealed partial class GraphCostReadOwnershipTests
{
    private readonly struct ProvisionalProjectionProbe : IGraphCostArithmetic<long, ExactInteger>
    {
        public static ExactInteger Zero => default;

        public static ExactInteger Import(
            long value
        ) => ExactInteger.From(value);

        public static ExactInteger Add(
            ExactInteger left,
            ExactInteger right
        ) => left.Add(right);

        public static ExactInteger Subtract(
            ExactInteger left,
            ExactInteger right
        ) => left.Subtract(right);

        public static int Compare(
            ExactInteger left,
            ExactInteger right
        ) => left.CompareTo(right);

        public static bool TryProject(
            ExactInteger exact,
            out long value
        ) => exact.TryToInt64(out value);

        public static long Project(
            ExactInteger exact
        ) => exact.TryToInt64(out var value)
            ? value
            : throw new ProvisionalProjectionSentinel();
    }

    private sealed class ProvisionalProjectionSentinel : InvalidOperationException;

    private sealed class WeightedTestClock : TimeProvider
    {
        private long _ticks;

        internal Func<long>? Observe { get; init; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Observe?.Invoke() ?? _ticks;

        internal void Advance(
            long ticks
        ) => _ticks += ticks;
    }

    private sealed class ThrowOnHashComparer : IEqualityComparer<string>
    {
        private readonly Exception _failure;

        private int _calls;
        private int _throwAt = -1;

        public ThrowOnHashComparer(
            Exception failure
        )
        {
            _failure = failure;
        }

        public bool Equals(
            string? left,
            string? right
        ) => StringComparer.Ordinal.Equals(left, right);

        public int GetHashCode(
            string value
        )
        {
            _calls++;

            if (_calls == _throwAt)
            {
                _throwAt = -1;

                throw _failure;
            }

            return StringComparer.Ordinal.GetHashCode(value);
        }

        internal void Arm(
            int relativeCall
        ) => _throwAt = _calls + relativeCall;
    }
}
