namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Theory]
    [MemberData(nameof(Identities))]
    public async Task Protect_CurrentWitnesses_PreserveLiteralsNativeAliasesAndConvertedPhysicalTuples(
        string target,
        string layout,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named: false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        using var protection = await operation.Protect(frame, cancellationToken);
        var from = protection.From!;
        var actualName = from.Value(from.Source.Metadata.FindProperty(nameof(GuardNode.Name))!);
        var actualId = from.Value(from.Source.Metadata.FindProperty(nameof(GuardNode.StorageId))!);
        var arcs = protection.Arcs.Count;
        var retained = protection.GenerationState.Generations.ToArray();
        var compactNodes = protection.Descriptor.Adjacency?.Tables
                .Any(table => table.Role is GraphAdjacencyTableRole.CompactNode)
            ?? false;

        var compactOriginals = protection.Descriptor.Adjacency?.Tables
                .Any(table => table.Role is GraphAdjacencyTableRole.CompactOriginal)
            ?? false;

        var converter = from.Source.Metadata.FindProperty(nameof(GuardNode.StorageId))!
            .GetRelationalTypeMapping()
            .Converter;

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: Close the completed/compensated pair-guard frame before observing retained ownership, rollback
        // disposition and independent native rows.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(FirstName, actualName);
        Assert.Equal(s_firstNode, actualId);
        Assert.IsType<GuidToStringConverter>(converter);
        Assert.Equal(
            self
                ? 1
                : 2,
            arcs);

        Assert.Equal(
            layout is "none"
                ? []
                : [1UL, 2UL],
            retained);

        Assert.Equal(layout is "nodes" or "both", compactNodes);
        Assert.Equal(layout is "originals" or "both", compactOriginals);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
    }

    [Theory]
    [MemberData(nameof(Absences))]
    public async Task Protect_AnAbsentCrossSourceIdentity_BlocksNativeInsertionUntilTheHostEnds(
        string target,
        string layout,
        bool named,
        bool reverse
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named, self: false, reverse);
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
        Exception? actFailure = null;
        var originals = -1;
        var affected = 0;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using (var protection = await operation.Protect(frame, cancellationToken))
            {
                originals = protection.Originals.Count;
            }

            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the Graph frame but keep its Host transaction active before testing whether the independent
            // native writer remains correctly blocked.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            pending = InsertOriginalAsync(
                writer,
                typeof(GuardOriginalB),
                s_originalId,
                reverse
                    ? SecondName
                    : FirstName,
                reverse
                    ? FirstName
                    : SecondName,
                "e" + (char)0x0301 + "dge ",
                enabled: true,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var actual = await CountAsync(observer, "GuardOriginalB", cancellationToken);

        // Assert
        Assert.Equal(0, originals);
        Assert.Equal(1, affected);
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Equal(holder, wait.BlockingThreadId);
        Assert.Equal(waiter, wait.WaitingThreadId);
        Assert.Contains("GuardOriginalB", wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal(3L, actual);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(BooleanModes))]
    public async Task Protect_ANativeReferenceBarrier_ProtectsSourceAndGlobalFilterExcludedPhysicalRows(
        string target,
        bool sourceExcluded
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "none", named: false, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new GuardOriginalA
                {
                    Graph = 7,
                    Tenant = 1,
                    StorageId = s_originalId,
                    Name = "hidden",
                    From = FirstName,
                    To = SecondName,
                    Enabled = !sourceExcluded,
                    Deleted = !sourceExcluded,
                    Payload = "before",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked = null;
        Exception? actFailure = null;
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
            pending = writer
                .Set<GuardOriginalA>()
                .IgnoreQueryFilters()
                .Where(row => row.Graph == 7
                    && row.Tenant == 1
                    && row.StorageId == s_originalId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Payload, "after"), watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception unexpected)
        {
            actFailure = unexpected;
        }

        actFailure = await FinishWaitAsync(transaction, writerTransaction, pending, actFailure);
        GraphReadCleanup.Throw(actFailure);

        await using var observer = database.CreateContext();
        var payload = await observer
            .Set<GuardOriginalA>()
            .IgnoreQueryFilters()
            .Where(row => row.Graph == 7 && row.StorageId == s_originalId)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Contains(
            "GuardOriginalA",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);

        Assert.Equal("after", payload);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(InvalidRetained))]
    public async Task Protect_EveryRetainedGeneration_RequiresItsActualFullDocumentAndCompleteCoverage(
        string target,
        string corruption
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", named: false, cancellationToken);
        await using var host = database.CreateContext();
        var descriptor = GraphModelMapping.Get(host.Model, typeof(GuardSimpleGraph));
        var generation = Table(host, descriptor, GraphAdjacencyTableRole.Generation);
        var shape = descriptor.StorageShape!;

        if (corruption is "document")
        {
            var document = Encoding.UTF8.GetBytes(shape.Document);
            document[0] ^= 1;
            var table = descriptor.Adjacency!.Tables.Single(role => role.Role is GraphAdjacencyTableRole.Generation);
            var mapping = host.Model.FindEntityType(table.EntityName)!.FindProperty("ShapeDocument")!
                .GetRelationalTypeMapping();

            await ExecuteSetupAsync(
                host,
                $$"""UPDATE {{generation}} SET `ShapeDocument` = @document WHERE `Generation` = 1""",
                [new MySqlGraphParameter("document", mapping, document, false)],
                cancellationToken);
        }
        else
        {
            await ExecuteSetupAsync(
                host,
                $$"""UPDATE {{generation}} SET `CoverageValidated` = 0 WHERE `Generation` = 1""",
                [],
                cancellationToken);
        }

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Operation(host, named: false, self: false);
        var facts = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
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
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
