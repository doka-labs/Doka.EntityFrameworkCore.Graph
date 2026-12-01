namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public void Append_FailedProjectionValidation_CompensatesThePendingRecordBeforeDisposal()
    {
        // Arrange
        var execution = Scope();
        var batch = new GraphDurationContributionBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(0, 1, new GraphDurationFunction(0, 0, 0), 0));
        var retainedAfterFailure = execution.RetainedRecords;
        var committed = batch.Count;
        batch.Dispose();

        // Assert
        Assert.Equal(
            GraphDurationFailureReason.InvalidRate,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);

        Assert.Equal(1, retainedAfterFailure);
        Assert.Equal(0, committed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Append_Raw_ConflictProjectionIsUnchargedAndSelectionValidationFollowsTheActualAttempt(
        long workLimit
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(7, 0, 1),
                0),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = workLimit,
                MaxRetainedSearchStates = 10,
            },
            TestContext.Current.CancellationToken);

        var batch = new GraphJourneyEdgeBatch<string, int>(execution, 1);
        var selectionCalls = 0;
        var rules = new GraphRules(GraphKind.Directed, true, true);

        // Act
        batch.Append(
            "T",
            11,
            EdgeKind.Directed,
            false,
            true,
            true,
            Node("T"),
            TimeSpan.FromTicks(7),
            source);

        var facts = batch[0];
        var projectedWork = execution.ExaminedTransitions;
        var arc = facts.Arc;
        var error = Record.Exception(() =>
        {
            if (GraphArcRules.Admit(
                rules,
                StringComparer.Ordinal,
                "S",
                GraphTraversalDirection.Forward,
                in arc,
                execution))
            {
                // WHY: Absent availability is unbounded; only this charged actual attempt reaches source selection.
                selectionCalls++;
                facts.ValidateDurationSelection();
            }
        });

        batch.Dispose();

        // Assert
        Assert.Equal(0, projectedWork);
        Assert.Equal(workLimit, execution.ExaminedTransitions);
        Assert.Equal(workLimit, selectionCalls);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(0, execution.RetainedRecords);

        if (workLimit == 0)
        {
            Assert.Equal(
                GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }
        else
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSources,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
    }
}
