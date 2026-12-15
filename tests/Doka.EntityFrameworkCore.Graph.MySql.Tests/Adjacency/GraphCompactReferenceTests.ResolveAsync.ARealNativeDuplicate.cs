namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ConflictModes))]
    public async Task ResolveAsync_ARealNativeDuplicate_RemainsPrimaryWhenFullRereadOrCleanupCannotComplete(
        string target,
        bool original,
        bool named,
        bool failReread
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var reread = new OperationCanceledException(
            "The current duplicate correlation was interrupted.",
            canceled.Token);

        var cleanup = new InvalidOperationException("The duplicate correlation reader cleanup failed after disposal.");
        var fault = new ReaderFault(reread, cleanup) { OnlyAfterDuplicate = true };
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        var binding = CreateBinding(host, named);
        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        // WHY: This deliberate extra native constraint creates an unrelated REAL1062. The
        // original allocator's full-key re-read must not relabel that conflict as a benign match.
        // Fixture-only DDL precedes the Host transaction and is never a product schema adjustment.
        await ExecuteAsync(
            host,
            $$"""
            ALTER TABLE {{Table(host, binding.Descriptor, role)}} ADD UNIQUE KEY `FaultGeneration`
            (`Generation`)
            """,
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        var wanted = batch[0];

        var parent = await OtherMapValuesAsync(host, protection, source, root, batch, cancellationToken);
        await NativeInsertAsync(host, table, parent, cancellationToken);

        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """;

        fault.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        fault.Enabled = failReread;

        var retainedBefore = execution.RetainedRecords;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                wanted,
                cancellationToken);
        });

        var native = fault.Duplicate;
        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(failure!);
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        var actualNative = Assert.IsType<MySqlException>(native);
        Assert.Same(actualNative, failure);
        Assert.Equal(1062, actualNative.Number);
        Assert.Equal(
            failReread
                ? 2
                : 0,
            secondaries.Length);

        if (failReread)
        {
            Assert.Same(reread, secondaries[0]);
            Assert.Same(cleanup, secondaries[1]);
            Assert.Equal(canceled.Token, reread.CancellationToken);
            Assert.True(
                Assert.IsType<FaultReader>(fault.Reader)
                    .InnerDisposed);
        }

        Assert.Null(beforePublisher);
        Assert.Same(native, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ConflictModes))]
    public async Task ResolveAsync_AFullyCorrelatedRealDuplicate_IsBenignOnlyAfterCleanReaderRelease(
        string target,
        bool original,
        bool named,
        bool cleanupFault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        var cleanup = new InvalidOperationException("A positively correlated duplicate could not close cleanly.");
        var fault = new ReaderFault(
            readFailure: null,
            cleanupFault
                ? cleanup
                : null)
        {
            OnlyAfterDuplicate = true,
            Enabled = cleanupFault,
        };

        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var values = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        fault.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """;

        // WHY: Real native interference inserts the same full tuple immediately before the
        // product INSERT. This creates an actual1062; no synthetic vendor exception is manufactured.
        // WHY: EF awaits this one-shot interceptor callback before the resolve operation and Host scope finish.
        // ReSharper disable once AccessToDisposedClosure
        fault.BeforeInsert = async operationCancellationToken =>
        {
            await NativeInsertAsync(host, table, values, operationCancellationToken);
        };

        var retainedBefore = execution.RetainedRecords;
        ulong id = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            id = await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var native = fault.Duplicate;
        var beforePublisher = native is null
            ? null
            : GraphFailures.Inspect(native);

        var actual = await UnsignedAsync(
            host,
            $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, role)}}
            """,
            cancellationToken);

        if (cleanupFault)
        {
            await frame.CompensateAsync(failure!, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        var duplicate = Assert.IsType<MySqlException>(native);
        Assert.Equal(1062, duplicate.Number);
        Assert.True(fault.Injected);
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Null(beforePublisher);

        if (cleanupFault)
        {
            Assert.Same(duplicate, failure);
            var secondary = Assert.Single(secondaries);
            Assert.Same(cleanup, secondary);
            Assert.Same(duplicate, facts.PrimaryFailure);
            Assert.True(
                Assert.IsType<FaultReader>(fault.Reader)
                    .InnerDisposed);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(id > 0);
            Assert.Equal(actual, id);
            Assert.Empty(secondaries);
            Assert.Null(facts.PrimaryFailure);
            Assert.True(facts.CompletionValidated);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARolledBackMappingHandle_StaysRevokedWhenAFreshTargetReissuesTheGeneration(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var source = Source(binding.Descriptor, original);
        var firstExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var firstFacts = new MySqlGraphMutationBoundary();
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        using var old = await MySqlGraphWriteProtection.BootstrapAsync(firstFrame, binding, s_scope, cancellationToken);
        using var firstRoot = MySqlGraphWriterSourceQuery.BindScope(
            firstFrame,
            source,
            old.GraphKey,
            MySqlGraphWriterLock.Share);

        using var firstRows = await firstRoot.ReadAsync(firstExecution, 8, cancellationToken);
        var firstRow = Assert
            .IsType<MySqlGraphRows<object?[]>>(firstRows)[0];

        var oldGeneration = old.GenerationState.TargetGeneration!.Value;
        await ResolveAsync(old, oldGeneration, source, firstRoot, firstRow, cancellationToken);
        var primary = new InvalidOperationException("The unvalidated target was abandoned.");
        await firstFrame.CompensateAsync(primary, cancellationToken);
        var reconciliation = old.ReconcileRollback();

        // WHY: Release the rolled-back compact authority and views before opening a fresh generation to test stale
        // authority rejection.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();

        // WHY: The first rows are released with the rolled-back authority before a fresh generation opens.
        // ReSharper disable once DisposeOnUsingVariable
        firstRows.Dispose();

        // WHY: The first root is released with the rolled-back authority before a fresh generation opens.
        // ReSharper disable once DisposeOnUsingVariable
        firstRoot.Dispose();

        // WHY: The old view is released with the rolled-back authority before a fresh generation opens.
        // ReSharper disable once DisposeOnUsingVariable
        old.Dispose();
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var fresh = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            fresh.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var rejected = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(old, oldGeneration, source, firstRoot, firstRow, cancellationToken);
        });

        var staleCommands = database.Probe.Commands;
        var id = await ResolveAsync(
            fresh,
            fresh.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<InvalidOperationException>(rejected, exactMatch: false);
        Assert.Empty(staleCommands);
        Assert.Equal(oldGeneration, fresh.GenerationState.TargetGeneration);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, reconciliation);
        Assert.True(id > 0);
        Assert.Equal(1L, count);
        Assert.Equal(0L, firstExecution.RetainedRecords);
        Assert.Same(primary, firstFacts.PrimaryFailure);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
