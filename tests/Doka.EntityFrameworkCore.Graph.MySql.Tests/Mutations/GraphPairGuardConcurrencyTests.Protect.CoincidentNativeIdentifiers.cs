namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(EndpointFamilies))]
    public async Task Protect_CoincidentNativeIdentifiers_DoNotAdmitAnOriginalFromAnotherEndpointFamily(
        string target,
        bool joined
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            "none",
            named: false,
            cancellationToken,
            joined: joined,
            family: "disjoint");

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "other-family",
                    From = FirstName,
                    To = SecondName,
                    FromStorageId = s_firstNode,
                    ToStorageId = s_secondNode,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var originals = protection.Originals.Count;
        var sourceKind = protection.From!
            .Root
            .Components(protection.From.Source.Key!, protection.From.Values)[0];

        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var otherFamily = await CountAsync(host, "GuardOriginalA", cancellationToken);

        // Assert
        Assert.Equal((byte)7, sourceKind);
        Assert.Equal(0, originals);
        Assert.Equal(1L, otherFamily);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(PresentRemovals))]
    public async Task Protect_PresentRemoval_ResolvesTheActualOriginalLocatorAndStoredOrientation(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Removal(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var original = protection.Originals.Single();
        var storedId = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.StorageId))!);
        var storedGraph = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Graph))!);
        var storedTenant = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Tenant))!);
        var storedLogicalName = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.Name))!);
        var storedFrom = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.From))!);
        var storedTo = original.Value(original.Source.Metadata.FindProperty(nameof(GuardOriginalB.To))!);
        var nodeCount = host
            .ChangeTracker
            .Entries<GuardNode>()
            .Count();

        var protectedFrom = protection.From is not null;
        var protectedTo = protection.To is not null;
        var generations = protection.GenerationState.Generations.ToArray();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(typeof(GuardOriginalB), original.Source.Metadata.ClrType);
        Assert.Equal(s_originalId, storedId);
        Assert.Equal(7L, storedGraph);
        Assert.Equal(1L, storedTenant);
        Assert.Equal("e" + (char)0x0301 + "dge ", storedLogicalName);
        Assert.Equal(GraphKind.Undirected, operation.Binding.Descriptor.Kind);
        Assert.Equal(SecondName, storedFrom);
        Assert.Equal(FirstName, storedTo);
        Assert.Equal(!named, protectedFrom);
        Assert.Equal(!named, protectedTo);
        Assert.Equal(
            layout is "none"
                ? []
                : [1UL, 2UL],
            generations);

        Assert.Equal(0, nodeCount);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(DerivedGuards))]
    public async Task Protect_EveryRetainedPairOrOwnerRow_IsLockedIndependentlyOfTheOriginalTable(
        string target,
        string layout,
        bool named,
        ulong generation,
        byte orientation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, present: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false);
        var descriptor = operation.Binding.Descriptor;
        var role = named
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc;

        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var column = named
            ? "Kind"
            : "Orientation";

        var root = writer
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .Where(row => EF.Property<ulong>(row, "Generation") == generation);

        if (!named)
        {
            root = root.Where(row => EF.Property<byte>(row, "Orientation") == orientation);
        }

        var selected = await root.SingleAsync(cancellationToken);
        var (sql, parameters) = KeyedNoOpUpdate(writer, descriptor, table, role, column, selected);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        var affected = -1;
        Exception? failure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using var protection = await operation.Protect(frame, cancellationToken);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();

            // WHY: An unchanged ordinary non-FK value still needs the derived row's exclusive
            // native lock. It cannot block on a parent-original FK check or an original-table DML.
            pending = ExecuteSetupAsync(writer, sql, parameters, watchdog.Token);
            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.RollbackAsync(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await FinishWaitAsync(transaction, writerTransaction, pending, failure);
        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var owners = await CountRoleAsync(observer, descriptor, role, cancellationToken);

        // Assert
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains(table.TableName, wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal("PRIMARY", wait.Blocking.Index);
        Assert.Contains(table.TableName, wait.Requested.Table, StringComparison.Ordinal);
        Assert.Equal(1, affected);
        Assert.Equal(
            named
                ? 2L
                : 4L,
            owners);

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task Protect_AZeroIsolatedCompactNode_IsRejectedBeforeLocalDerivedWork(
        string target,
        bool compactOriginals
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            compactOriginals
                ? "both"
                : "nodes",
            named: false,
            cancellationToken);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var table = operation.Binding.Descriptor.Adjacency!.Tables.Single(table
            => table.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = host.Model.FindEntityType(table.EntityName)!;
        var nodeKey = operation.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode)
            .Key!;

        var name = "N"
            + nodeKey
                .Components
                .Single(component => component.Path[^1] is nameof(GuardNodeKey.Name))
                .Index
                .ToString(CultureInfo.InvariantCulture);

        var selected = await host
            .Set<Dictionary<string, object>>(table.EntityName)
            .AsNoTracking()
            .SingleAsync(
                row => EF.Property<ulong>(row, "Generation") == 1UL && EF.Property<string>(row, name) == FirstName,
                cancellationToken);

        var old = (ulong)selected["Node"];
        await ExecuteSetupAsync(
            host,
            $$"""
            UPDATE {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    GraphAdjacencyTableRole.CompactNode)
            }} SET `Node` = 0 WHERE `Node` = @old
            """,
            [new MySqlGraphParameter("old", metadata.FindProperty("Node")!.GetRelationalTypeMapping(), old, false)],
            cancellationToken);

        var actualZero = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, operation.Binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
            }} WHERE `Generation` = 1 AND `Node` = 0
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await operation.Protect(frame, cancellationToken);
        });

        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1L, actualZero);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Contains("positive", failure.Message, StringComparison.Ordinal);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    private static (string Sql, List<MySqlGraphParameter> Parameters) KeyedNoOpUpdate(
        NativeContext writer,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableDescriptor table,
        GraphAdjacencyTableRole role,
        string column,
        Dictionary<string, object> selected
    )
    {
        var metadata = writer.Model.FindEntityType(table.EntityName)!;
        var store = StoreObjectIdentifier.Table(table.TableName, table.Schema);
        var helper = writer.GetService<ISqlGenerationHelper>();
        List<MySqlGraphParameter> parameters = [];
        List<string> predicates = [];

        var keyProperties = metadata.FindPrimaryKey()!.Properties;

        // WHY: Build native key predicates in the declared primary-key tuple order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < keyProperties.Count; propertyIndex++)
        {
            var property = keyProperties[propertyIndex];
            var name = "key" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), selected[property.Name], false));

            predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
        }

        var sql = $$"""
            UPDATE {{Table(writer, descriptor, role)}} FORCE INDEX (`PRIMARY`) SET `{{column}}` = `{{column}}`
            WHERE {{string.Join(" AND ", predicates)}}
            """;

        return (sql, parameters);
    }
}
