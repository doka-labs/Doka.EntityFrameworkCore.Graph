namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Protects the actual complete graph-domain index gap without guessing a missing physical PK.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ActualMissingDomainGap_BlocksMatchingInsertButNotDisjointGraph(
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

        await using var unopened = database.CreateContext();
        await using var writer = new MySqlConnection(
            unopened.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string missingInsert =
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (77,7,0,1007)";

        // Act
        var blocked =
            await Record.ExceptionAsync(async () => await ExecuteAsync(writer, missingInsert, cancellationToken));

        var independent = await ExecuteAsync(
            writer,
            "INSERT INTO `AbsenceOwners` (`RowId`,`Id`,`Revision`,`Incarnation`) VALUES (110,11,0,1011)",
            cancellationToken);

        await receipt.RequireAbsentAsync(frame, cancellationToken);

        // WHY: Release receipt before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        receipt.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        var afterRelease = await ExecuteAsync(writer, missingInsert, cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(blocked)
                .Number);

        Assert.Equal(1, independent);
        Assert.Equal(1, afterRelease);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.FinalIdentityVerified);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
