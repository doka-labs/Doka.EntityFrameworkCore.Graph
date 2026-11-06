namespace Doka.Graph;

/// <summary>Opens exact contributions per demand under the original view, clock and Count authority.</summary>
internal interface IGraphDurationContributionSource
{
    /// <summary>Reopens for arbitrary demand order after the consumer reserves cursor administration.</summary>
    ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
