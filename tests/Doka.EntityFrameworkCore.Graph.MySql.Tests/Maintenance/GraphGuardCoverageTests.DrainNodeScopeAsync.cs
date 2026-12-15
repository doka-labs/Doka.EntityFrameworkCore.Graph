namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Constant exclusive output keeps existing-row and absent-scope barriers while disjoint scope writes proceed.
    /// </summary>
    [Theory]
    [MemberData(nameof(DrainProjections))]
    public async Task DrainNodeScopeAsync_Exclusive_DrainPreservesNativeBarriersAndChangesOnlyReturnedColumns(
        string target,
        bool wideReference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "both",
            true,
            cancellationToken);

        var projection = new DrainProjection(rewrite: false, indexHint: "FORCE INDEX");
        await using var context = database.CreateContext(interceptor: projection);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "UPDATE `MaintNodes` SET `Payload` = REPEAT('x', 262144) WHERE `GraphId` = 7",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(MaintenanceFixture.NamedGraph));
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var table = new MySqlGraphMutationTable(node.Metadata, context.GetService<ISqlGenerationHelper>());
        projection.WideColumns = string.Join(", ", table.Properties.Select(property => table.Column(property)));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        // Act
        await DrainNodeScopeAsync(frame, node, table, wideReference, cancellationToken);
        var update = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            UPDATE `MaintNodes` SET `Payload` = 'competing'
            WHERE `StorageId` = UNHEX('11111111111111111111111111111111')
            """,
            cancellationToken));

        var insertion = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('55555555555555555555555555555555'), 7, 'absent', 1, 'competing')
            """,
            cancellationToken));

        var disjoint = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            "UPDATE `MaintNodes` SET `Payload` = 'disjoint' WHERE `GraphId` = 99",
            cancellationToken));

        var retained = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);
        var released = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            competitor,
            """
            UPDATE `MaintNodes` SET `Payload` = 'released'
            WHERE `StorageId` = UNHEX('11111111111111111111111111111111')
            """,
            cancellationToken));

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(update)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(insertion)
                .Number);

        Assert.Null(disjoint);
        Assert.Null(released);
        AssertDrainProjection(projection, table, wideReference);
        Assert.Equal(0L, retained);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AssertDrainProjection(
        DrainProjection projection,
        MySqlGraphMutationTable table,
        bool wideReference
    )
    {
        Assert.Equal(
            wideReference
                ? table.Properties.Length
                : 1,
            projection.FieldCount);

        if (wideReference)
        {
            Assert.Contains("Payload", projection.FieldNames);
        }
        else
        {
            Assert.DoesNotContain("Payload", projection.FieldNames);
        }

        Assert.Equal(4, projection.RowsRead);
        Assert.Contains(" FORCE INDEX (", projection.Sql, StringComparison.Ordinal);
        Assert.EndsWith(" FOR UPDATE", projection.Sql, StringComparison.Ordinal);
    }
}
