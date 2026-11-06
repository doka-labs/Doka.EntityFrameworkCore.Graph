using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Publishes completed numeric ledgers using a fixed vocabulary without retaining query payloads.</summary>
internal sealed class GraphExecutionMetrics
{
    private readonly Histogram<long> _capacity;
    private readonly Histogram<long> _magnitude;
    private readonly Histogram<long> _ownership;
    private readonly Histogram<long> _scopes;
    private readonly Histogram<long> _work;

    internal GraphExecutionMetrics(
        Meter meter
    )
    {
        _scopes = meter.CreateHistogram<long>(
            GraphTelemetry.ExecutionScopesInstrumentName,
            "{scope}",
            "Root budget scopes contributing to one logical execution ledger.");

        _work = meter.CreateHistogram<long>(
            GraphTelemetry.ExecutionWorkInstrumentName,
            "{work}",
            "Completed mechanical work in the fixed selected category.");

        _ownership = meter.CreateHistogram<long>(
            GraphTelemetry.ExecutionOwnershipInstrumentName,
            "{record}",
            "Logical retained ownership; peak is simultaneous across participating scopes, not a sum of peaks.");

        _capacity = meter.CreateHistogram<long>(
            GraphTelemetry.ExecutionCapacityInstrumentName,
            "{slot}",
            "Graph-owned active backing slots and growth events, not physical heap or process bytes.");

        _magnitude = meter.CreateHistogram<long>(
            GraphTelemetry.ExecutionMagnitudeInstrumentName,
            "By",
            "Maximum signed encoding bytes of examined exact-number values.");
    }

    internal bool IsEnabled => _scopes.Enabled
        || _work.Enabled
        || _ownership.Enabled
        || _capacity.Enabled
        || _magnitude.Enabled;

    /// <summary>Copies and freezes the sole aggregate ledger only after native cleanup has completed.</summary>
    internal void Complete(
        GraphExecutionObservations? observations,
        in TagList tags
    )
    {
        if (observations is null)
        {
            return;
        }

        try
        {
            Publish(observations.CloseAndCapture(), tags);
        }
        catch (Exception)
        {
            // WHY: Optional metric collection and Host callbacks cannot replace the graph result.
        }
    }

    private void Publish(
        GraphExecutionObservations.Snapshot snapshot,
        TagList tags
    )
    {
        tags.Add(
            "graph.ledger",
            snapshot.IsValid
                ? "valid"
                : "invalid");

        Record(_scopes, snapshot.ScopeCount, tags);

        if (_work.Enabled)
        {
            for (var index = 0; index < (int)GraphObservationMetric.Count; index++)
            {
                var value = snapshot.Work((GraphObservationMetric)index);

                if (value != 0)
                {
                    var selected = tags;
                    selected.Add("graph.work", Names.Work[index]);
                    Record(_work, value, selected);
                }
            }
        }

        if (_ownership.Enabled)
        {
            RecordOwnership(snapshot.ObservedRetained, "retained", tags);
            RecordOwnership(snapshot.ObservedPeak, "peak", tags);
            RecordOwnership(snapshot.Acquired, "acquired", tags);
            RecordOwnership(snapshot.Released, "released", tags);

            foreach (var role in snapshot.Roles)
            {
                if (role.Acquired == 0
                    && role.Released == 0)
                {
                    continue;
                }

                var selected = tags;
                selected.Add("graph.role", Names.Role[(int)role.Role]);
                RecordOwnership(role.Current, "retained", selected);
                RecordOwnership(role.Peak, "peak", selected);
                RecordOwnership(role.Acquired, "acquired", selected);
                RecordOwnership(role.Released, "released", selected);
            }
        }

        if (_capacity.Enabled)
        {
            foreach (var capacity in snapshot.Capacities)
            {
                if (capacity.AddedSlots == 0
                    && capacity.WithdrawnSlots == 0)
                {
                    continue;
                }

                var selected = tags;
                selected.Add("graph.storage", Names.Capacity[(int)capacity.Storage]);
                RecordCapacity(capacity.Current, "retained", selected);
                RecordCapacity(capacity.Peak, "peak", selected);
                RecordCapacity(capacity.AddedSlots, "added", selected);
                RecordCapacity(capacity.WithdrawnSlots, "withdrawn", selected);
                RecordCapacity(capacity.Growths, "growths", selected);
            }
        }

        if (_magnitude.Enabled)
        {
            foreach (var magnitude in snapshot.Magnitudes)
            {
                if (magnitude.Observations == 0)
                {
                    continue;
                }

                var selected = tags;
                selected.Add("graph.numeric", Names.Magnitude[(int)magnitude.Numeric]);
                Record(_magnitude, magnitude.MaximumSignedBytes, selected);
            }
        }
    }

    private void RecordOwnership(
        long value,
        string measure,
        TagList tags
    )
    {
        tags.Add("graph.measure", measure);
        Record(_ownership, value, tags);
    }

    private void RecordCapacity(
        long value,
        string measure,
        TagList tags
    )
    {
        tags.Add("graph.measure", measure);
        Record(_capacity, value, tags);
    }

    private static void Record(
        Histogram<long> instrument,
        long value,
        in TagList tags
    )
    {
        try
        {
            instrument.Record(value, tags);
        }
        catch (Exception)
        {
            // WHY: A failing Host subscriber cannot prevent another numeric category from completing.
        }
    }

    /// <summary>Defers the fixed category vocabulary until numeric measurements are actually published.</summary>
    private static class Names
    {
        internal static readonly string[] Work = Enum.GetNames<GraphObservationMetric>();
        internal static readonly string[] Role = Enum.GetNames<GraphRetainedRole>();
        internal static readonly string[] Capacity = Enum.GetNames<GraphObservationStorage>();
        internal static readonly string[] Magnitude = Enum.GetNames<GraphObservationNumeric>();
    }
}
