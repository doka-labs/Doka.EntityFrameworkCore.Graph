namespace Doka.Graph;

internal sealed partial class GraphExecutionObservations
{
    /// <summary>Owns numeric copies with no reference to its collector, scope, source or graph values.</summary>
    internal sealed class Snapshot
    {
        private readonly CapacityObservation[] _capacities;
        private readonly MagnitudeObservation[] _magnitudes;
        private readonly RetainedObservation[] _roles;
        private readonly long[] _work;

        internal Snapshot(
            RetainedObservation[] roles,
            long[] work,
            CapacityObservation[] capacities,
            MagnitudeObservation[] magnitudes,
            GraphObservationInvalidity invalidity,
            long retained,
            long peak,
            long acquired,
            long released,
            long recordingOperations,
            long captures,
            long peakRoleCellsCopied,
            long snapshotEntriesCopied,
            long scopeCount
        )
        {
            _roles = roles;
            _work = work;
            _capacities = capacities;
            _magnitudes = magnitudes;
            Invalidity = invalidity;
            ObservedRetained = retained;
            ObservedPeak = peak;
            Acquired = acquired;
            Released = released;
            RecordingOperations = recordingOperations;
            CapturedSnapshots = captures;
            PeakRoleCellsCopied = peakRoleCellsCopied;
            SnapshotEntriesCopied = snapshotEntriesCopied;
            ScopeCount = scopeCount;
        }

        internal GraphObservationInvalidity Invalidity { get; }
        internal bool IsValid => Invalidity is GraphObservationInvalidity.None;
        internal long ObservedRetained { get; }
        internal long ObservedPeak { get; }
        internal long Acquired { get; }
        internal long Released { get; }
        internal long RecordingOperations { get; }
        internal long CapturedSnapshots { get; }
        internal long PeakRoleCellsCopied { get; }
        internal long SnapshotEntriesCopied { get; }
        internal long ScopeCount { get; }
        internal ReadOnlySpan<RetainedObservation> Roles => _roles;
        internal ReadOnlySpan<CapacityObservation> Capacities => _capacities;
        internal ReadOnlySpan<MagnitudeObservation> Magnitudes => _magnitudes;

        internal RetainedObservation Role(
            GraphRetainedRole role
        ) => (uint)role < (uint)_roles.Length
            ? _roles[(int)role]
            : default;

        internal CapacityObservation Capacity(
            GraphObservationStorage storage
        ) => (uint)storage < (uint)_capacities.Length
            ? _capacities[(int)storage]
            : default;

        internal MagnitudeObservation Magnitude(
            GraphObservationNumeric numeric
        ) => (uint)numeric < (uint)_magnitudes.Length
            ? _magnitudes[(int)numeric]
            : default;

        internal long Work(
            GraphObservationMetric metric
        ) => (uint)metric < (uint)_work.Length
            ? _work[(int)metric]
            : 0;
    }
}
