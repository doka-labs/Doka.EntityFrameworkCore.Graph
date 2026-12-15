namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphInstalledWorksetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_ExternallyDeletedClaimedOwner_RequiresHostAbortWithoutCommittingTheHostSentinel(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureInstalledComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeCompositeNode
            {
                Tenant = 1,
                Graph = 7,
                Kind = 55,
                Local = "host-sentinel",
            });

        await context.SaveChangesAsync(cancellationToken);
        var binding = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
            session,
            GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
            cancellationToken);

        var native = (MySqlGraphWorkset<NativeNodeKey>)workset;
        await workset.SeedAsync(new NativeNodeKey(2, "a"), cancellationToken);
        var owner = binding.Descriptor.Workset.Model.FindEntityType(binding.Descriptor.Workset.OwnerEntityName)!;

        await using var delete = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        delete.Transaction = transaction.GetDbTransaction();
        delete.CommandText = "DELETE FROM `NativeWorkOwner` WHERE `OperationId`=@op AND `G0`=@tenant AND `G1`=@graph";
        delete.Parameters.Add(
            owner.FindProperty("OperationId")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@op", native.OperationId, false));

        delete.Parameters.Add(
            owner.FindProperty("G0")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@tenant", 1L, false));

        delete.Parameters.Add(
            owner.FindProperty("G1")!
                .GetRelationalTypeMapping()
                .CreateParameter(delete, "@graph", 7L, false));

        var deleted = await delete.ExecuteNonQueryAsync(cancellationToken);
        var rowsAfterDelete = await TotalRowsAsync(context, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await workset.DisposeAsync());
        var hostTransactionPreserved = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        await session.DisposeAsync();
        await using var observer = database.CreateContext();
        var sentinelCommitted = await observer
            .Set<NativeCompositeNode>()
            .AnyAsync(
                row => row.Tenant == 1 && row.Graph == 7 && row.Kind == 55 && row.Local == "host-sentinel",
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, deleted);
        Assert.Equal(0, rowsAfterDelete);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(
            failures,
            failure => failure is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });

        Assert.True(native.RequiresHostAbort);
        Assert.False(native.RequiresSessionDiscard);
        Assert.True(hostTransactionPreserved);
        Assert.False(sentinelCommitted);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
