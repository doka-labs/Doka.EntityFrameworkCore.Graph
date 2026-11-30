namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Serializes listener-sensitive tests without changing production instrumentation.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GraphTelemetryIsolation
{
    /// <summary>Gets the isolated listener test collection name.</summary>
    public const string Name = "Graph native telemetry";
}

/// <summary>Collects only this test's actual execution flow, never unrelated test payloads.</summary>
internal sealed class GraphTelemetryProbe : IDisposable
{
    // WHY: The ActivitySource and Meter listeners are process-wide and receive no test context; AsyncLocal keeps this
    // probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<object?> s_owner = new();
    private readonly ActivityListener _activities;
    private readonly MeterListener _metrics;
    private readonly object _owner = new();
    private readonly object? _previous;

    internal GraphTelemetryProbe(
        bool sampled = true,
        bool metrics = true
    )
    {
        _previous = s_owner.Value;
        s_owner.Value = _owner;
        _activities = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == GraphTelemetry.ActivitySourceName,
            Sample = (ref _) => sampled && IsOwner
                ? ActivitySamplingResult.AllDataAndRecorded
                : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (IsOwner)
                {
                    Activities.Add(activity);
                }
            },
        };

        ActivitySource.AddActivityListener(_activities);
        _metrics = new MeterListener();
        _metrics.InstrumentPublished = (instrument, listener) =>
        {
            if (metrics && instrument.Meter.Name == GraphTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };

        _metrics.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (IsOwner)
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                Measurements.Add(new Measurement(instrument.Name, measurement, tags.ToArray()));
            }
        });

        _metrics.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            if (IsOwner)
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                Measurements.Add(new Measurement(instrument.Name, measurement, tags.ToArray()));
            }
        });

        _metrics.Start();
    }

    internal List<Activity> Activities { get; } = [];
    internal List<Measurement> Measurements { get; } = [];
    private bool IsOwner => ReferenceEquals(s_owner.Value, _owner);

    public void Dispose()
    {
        _metrics.Dispose();
        _activities.Dispose();
        s_owner.Value = _previous;
    }

    internal sealed record Measurement(
        string Name,
        double Value,
        KeyValuePair<string, object?>[] Tags
    );
}

/// <summary>Injects actual framework callback failures after Activity has changed its ambient context.</summary>
internal sealed class GraphTelemetryThrowingListener : IDisposable
{
    private readonly ActivityListener _listener;

    internal GraphTelemetryThrowingListener(
        bool failStarted,
        bool failStopped
    )
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == GraphTelemetry.ActivitySourceName,
            Sample = static (ref _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                Started = activity;

                if (failStarted)
                {
                    throw Failure;
                }
            },
            ActivityStopped = activity =>
            {
                Stopped = activity;

                if (failStopped)
                {
                    throw Failure;
                }
            },
        };

        ActivitySource.AddActivityListener(_listener);
    }

    internal Exception Failure { get; } = new InvalidOperationException("Host telemetry callback failure");
    internal Activity? Started { get; private set; }
    internal Activity? Stopped { get; private set; }

    public void Dispose() => _listener.Dispose();
}
