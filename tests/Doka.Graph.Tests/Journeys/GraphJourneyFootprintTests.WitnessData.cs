namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
    internal static object? WitnessData(
        GraphJourney<string, string, int>? journey
    )
    {
        if (journey is null)
        {
            return null;
        }

        var steps = new object[journey.Count];

        for (var index = 0; index < steps.Length; index++)
        {
            var step = journey[index];
            steps[index] = new
            {
                edge = step.Edge.Key,
                from = step.From.Key,
                to = step.To.Key,
                visitArrival = step.VisitArrivalUtc.Ticks,
                departure = step.DepartureUtc.Ticks,
                arrival = step.ArrivalUtc.Ticks,
                kind = step.Edge.Kind.ToString(),
                step.IsReversed,
            };
        }

        return new
        {
            start = journey.Start.Key,
            end = journey.End.Key,
            hops = journey.Count,
            firstDeparture = journey.FirstDepartureUtc?.Ticks,
            arrival = journey.ArrivalUtc.Ticks,
            duration = journey.Duration.Ticks,
            initialDelay = journey.InitialDelay.Ticks,
            totalWaiting = journey.TotalWaiting.Ticks,
            steps,
        };
    }

    private static object? ErrorData(
        Exception? error,
        GraphJourneyFootprintFixtures.FailureControl? control
    )
    {
        if (error is null)
        {
            return null;
        }

        var leaves = error is AggregateException aggregate
            ? aggregate.Flatten()
                .InnerExceptions
            : new List<Exception> { error }.AsReadOnly();

        var records = new object[leaves.Count];

        for (var index = 0; index < records.Length; index++)
        {
            var leaf = leaves[index];
            records[index] = new
            {
                type = leaf.GetType()
                    .Name,
                originalReadMarker = ReferenceEquals(leaf, control?.ReadMarker),
                originalCleanupMarker = ReferenceEquals(leaf, control?.CleanupMarker),
                journeyReason = (leaf as GraphJourneyException)?.JourneyReason.ToString(),
                budget = (leaf as GraphBudgetExceededException)?.Budget.ToString(),
                originalOperationToken = leaf is OperationCanceledException canceled && control is not null
                    ? canceled.CancellationToken == control.OperationToken
                    : (bool?)null,
            };
        }

        return new
        {
            type = error.GetType()
                .Name,
            leaves = records,
        };
    }

    /// <summary>Contains report inputs; errors are projected without serializing execution identity.</summary>
    internal sealed record Report(
        string Case,
        string Mode,
        string Scope,
        object ImmutableInput,
        GraphJourneyDiagnostics Diagnostics,
        GraphJourneyFootprintFixtures.RecorderReport Io,
        long? FinalRetained,
        long? Examined,
        long? BudgetPeak,
        object Outcome,
        Stages? Stages = null
    );

    /// <summary>Names optional actual lifetime samples, never another whole-operation peak.</summary>
    internal sealed record Stages(
        GraphExecutionObservations.Snapshot? BeforeOutput,
        GraphExecutionObservations.Snapshot? WithOutput,
        GraphExecutionObservations.Snapshot? CancellationGate
    );
}
