namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rechecks the original absence shape after effects rather than creating a late baseline.</summary>
    [Theory]
    [MemberData(nameof(EffectCases))]
    public async Task RecordPossibleEffect_OwnEffect_CannotReplaceAMissingOwnerReceipt(
        string target,
        bool insertMissing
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
        using var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, Request(binding), cancellationToken)
            ?? throw new InvalidOperationException("The actual owner was expected absent.");

        // Act
        boundary.RecordPossibleEffect();
        await ExecuteFrameAsync(
            frame,
            insertMissing
                ? "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (70,7,0,1007)"
                : "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        var failure =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(frame, cancellationToken));

        if (failure is not null)
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes receipt and frame before var missingCount = await context and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var missingCount = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 7, cancellationToken);

        var independentCount = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 11, cancellationToken);

        // Assert
        if (insertMissing)
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Same(failure, boundary.PrimaryFailure);
            Assert.True(boundary.MarkerRolledBack);
        }
        else
        {
            Assert.Null(failure);
            Assert.Null(boundary.PrimaryFailure);
        }

        Assert.Equal(0, missingCount);
        Assert.Equal(
            insertMissing
                ? 0
                : 1,
            independentCount);

        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Invalidates forward receipt use even after genuine same-epoch marker compensation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RecordPossibleEffect_ReconciledAbsenceReceipt_CannotRefreshIntoAnotherOperation(
        string target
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
        using var receipt =
            await MySqlGraphHostDomainProtection.TryAcquireOwnerAbsenceAsync(frame, Request(binding), cancellationToken)
            ?? throw new InvalidOperationException("The actual owner was expected absent.");

        var primary = new InvalidOperationException("Original unrelated Host effect failure.");

        // Act
        boundary.RecordPossibleEffect();
        await ExecuteFrameAsync(
            frame,
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        await frame.CompensateAsync(primary, cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(frame, cancellationToken)
            ?? throw new InvalidOperationException("The original cleanup witness must be available.");

        var result = await receipt.ReconcileRollbackAsync(frame, boundary, witness, cancellationToken);
        var rejected =
            await Record.ExceptionAsync(async () => await receipt.RequireAbsentAsync(frame, cancellationToken));

        // WHY: The Act phase deliberately closes receipt and frame before var restored = await context and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var restored = await context
            .Set<Owner>()
            .CountAsync(row => row.Id == 11, cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.NativeLocksRetained, result);
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, restored);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
