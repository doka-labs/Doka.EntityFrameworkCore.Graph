namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Protects physical rows excluded by EF population or source predicates.</summary>
    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task ExecuteAsync_PhysicalRange_BlocksPresenceAndFilterChangesIncludingEmptyGaps(
        string target,
        string range
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var graph = source.Metadata.FindProperty(nameof(Detail.GraphId))!;
        using var physical = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>
            {
                [graph] = range is "empty"
                    ? 9L
                    : 7L,
            },
            cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        var mutation = range switch
        {
            "global-hidden" => "UPDATE `SharedRows` SET `Visible`=1 WHERE `Partition`='ALPHA' AND `Storage`=105",
            "source-hidden" => "UPDATE `SharedRows` SET `Enabled`=1 WHERE `Partition`='ALPHA' AND `Storage`=104",
            "presence" => """
                UPDATE `SharedRows` SET `Cost`=0,`PresenceMarker`=1
                WHERE `Partition`='ALPHA' AND `Storage`=107
                """,
            _ => """
                INSERT INTO `SharedRows`
                (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`Cost`,`PresenceMarker`)
                VALUES ('ALPHA',201,9,101,1,2,1,1,0,1)
                """,
        };

        // Act
        var failure =
            await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(writer, mutation, cancellationToken));

        // WHY: Release physical before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        physical.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
