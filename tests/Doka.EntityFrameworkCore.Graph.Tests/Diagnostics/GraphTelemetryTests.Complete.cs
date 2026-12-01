namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphTelemetryTests
{
    /// <summary>A context captured before completion cannot suppress a later independent operation.</summary>
    [Fact]
    public async Task Complete_DisposedOwnerInACapturedContext_DoesNotHideALaterOperation()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var original = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Group,
            "Microsoft.EntityFrameworkCore.Sqlite");

        var captured = ExecutionContext.Capture();
        Task<int>? resumed = null;

        // Act
        original!.Complete(null);

        // WHY: Dispose the completed original observation before resuming a captured ExecutionContext to prove it
        // cannot hide a later independent operation.
        // ReSharper disable once DisposeOnUsingVariable
        original.Dispose();
        ExecutionContext.Run(
            captured!,
            _ => resumed = GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.Path,
                "Microsoft.EntityFrameworkCore.Sqlite",
                9,
                static (value, operationCancellationToken) =>
                {
                    operationCancellationToken.ThrowIfCancellationRequested();

                    return Task.FromResult(value);
                },
                null,
                TestContext.Current.CancellationToken),
            null);

        var result = await resumed!;

        // Assert
        Assert.Equal(9, result);
        Assert.Equal(
            ["graph.mutation.group", "graph.query.path"],
            listener.Activities.Select(activity => activity.OperationName));

        Assert.Equal(2, listener.Measurements.Count(item => item.Name == GraphTelemetry.OperationsInstrumentName));
    }
}
