namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Never borrows absence across another binding, a later acquisition or disposed state.</summary>
    [Theory]
    [MemberData(nameof(LifetimeCases))]
    public async Task Dispose_OriginalAbsenceLifetime_DoesNotWidenOrRefresh(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, false, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(AbsenceGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        frame.BindHostDefinitions([binding]);
        var request = Request(binding);
        using var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, request, cancellationToken)
            ?? throw new InvalidOperationException("The original actual owner must be missing.");

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (mode is "disposed")
            {
                // WHY: This explicit receipt.Dispose call is the lifecycle action whose completion/failure or
                // immediate rejection is observed; lexical cleanup cannot replace that timed test action.
                // ReSharper disable once DisposeOnUsingVariable
                receipt.Dispose();
                await receipt.RequireAbsentAsync(frame, cancellationToken);
            }
            else
            {
                var candidate = request;

                if (mode is "replacement")
                {
                    candidate = Request(GraphBinding.Create(context, typeof(AbsenceGraph)));
                }
                else
                {
                    boundary.RecordPossibleEffect();
                    await ExecuteFrameAsync(
                        frame,
                        "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
                        cancellationToken);
                }

                using var late = await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(
                    frame,
                    candidate,
                    cancellationToken);
            }
        });

        // WHY: Receipt is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await frame.CompensateAsync(
            failure ?? new InvalidOperationException("Expected original lifetime rejection."),
            cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (if (mode is "late")); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        if (mode is "late")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else if (mode is "disposed")
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
        }

        Assert.Same(failure, boundary.PrimaryFailure);
        Assert.Equal(mode is "late", boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
