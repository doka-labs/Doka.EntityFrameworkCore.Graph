namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Actual native derived state must agree even when an interceptor fabricates an affected count.</summary>
    [Theory]
    [MemberData(nameof(LocalDmlFaults))]
    public async Task PutOriginalAsync_LocalDerivedPostconditions_RejectSuppressedWritesWithFakeAffectedCounts(
        string target,
        string layout,
        bool named,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        var fault = new SuppressedDerivedWrite();
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, named, cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (55)",
            cancellationToken);

        var operation = OriginalOperation(context, named, stage is "insert-arc");
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = stage is "insert-arc"
            ? await InsertOriginalAsync(protection, named, cancellationToken)
            : protection.Originals.Single();

        var arc = protection.Table(
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var selected = stage switch
        {
            "delete-owner" => protection.Table(GraphAdjacencyTableRole.MultiOwner),
            "delete-map" => protection.Table(GraphAdjacencyTableRole.CompactOriginal),
            _ => arc,
        };

        fault.Prefix = $$"""
            {{(stage is "insert-arc"
                ? "INSERT INTO "
                : "DELETE FROM ")}}{{selected.Address}}
            """;

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (stage is "insert-arc")
            {
                await MySqlGraphAdjacencyStore.PutOriginalAsync(
                    protection,
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken);
            }
            else
            {
                await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
                    protection,
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken);
            }
        });

        fault.Armed = false;

        // WHY: Release derived protection before measuring the retained ledger and compensating the rejected
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        var retained = execution.RetainedRecords;
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The derived rejection was lost."),
            CancellationToken.None);

        var restored = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{arc.Address}} WHERE `S0` = 7 AND `Generation` = 1""",
            cancellationToken);

        var prefix = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintGraphs` WHERE `Id` = 55",
            cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.True(fault.Invoked);
        Assert.Equal(4L, restored);
        Assert.Equal(1L, prefix);
        Assert.Equal(0L, retained);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
