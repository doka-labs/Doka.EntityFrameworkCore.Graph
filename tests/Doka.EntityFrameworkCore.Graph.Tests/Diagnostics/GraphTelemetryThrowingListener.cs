namespace Doka.EntityFrameworkCore.Graph.Tests;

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
