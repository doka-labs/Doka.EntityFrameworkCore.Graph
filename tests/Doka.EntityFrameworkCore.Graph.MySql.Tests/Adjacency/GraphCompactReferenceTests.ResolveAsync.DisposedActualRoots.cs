namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_DisposedActualRoots_AreRejectedBeforeMapIoEvenWhileTheirOwnedBatchIsAlive(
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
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

        // WHY: Revoke the compact source root before asserting the original-coordinate resolution fails without
        // native dispatch.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARealCurrentBatchOfAnotherFrameAndScope_CannotBorrowThisProtection(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);

        // WHY: Exercise foreign-frame ownership with independent live data. Sharing the physical
        // tables would turn this invariant test into a dependency on bootstrap's lock footprint.
        await using var otherDatabase = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await using var otherHost = otherDatabase.CreateContext();
        await OpenAsync(host, cancellationToken);
        await OpenAsync(otherHost, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var otherTransaction = await otherHost.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var otherBinding = CreateBinding(otherHost, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var otherExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var otherFacts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            otherFacts,
            cancellationToken);

        var source = Source(binding.Descriptor, original);
        var otherSource = Source(otherBinding.Descriptor, original);
        using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
            otherFrame,
            otherSource,
            GraphInstanceKey.Of(new ScopeKey(2, 11, 8)),
            MySqlGraphWriterLock.Share);

        using var otherRows = await otherRoot.ReadAsync(otherExecution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(otherRows)[0];

        // WHY: Establish the foreign witness before this scope's barrier; the ownership test
        // must not depend on incidental neighboring InnoDB range-lock footprints during setup.
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                otherRoot,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await otherFrame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await otherFrame.DisposeAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(otherFacts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_NativeAllocatorInterference_IsCorrelatedByFullIdentityInsteadOfExpectedSequence(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        var interference = new ReaderFault(readFailure: null, cleanupFailure: null);
        await using var host = database.CreateContext(interceptor: interference);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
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
        var row = batch[0];
        var role = Role(original);
        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var otherValues = await OtherMapValuesAsync(host, protection, source, root, batch, cancellationToken);
        var wantedValues = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        interference.InsertPrefix = $$"""INSERT INTO {{Table(host, binding.Descriptor, role)}}""";
        interference.BeforeInsert = async operationCancellationToken =>
        {
            // WHY: EF awaits this one-shot interceptor callback before the resolve operation and Host scope finish.
            // ReSharper disable once AccessToDisposedClosure
            await NativeInsertAsync(host, table, otherValues, operationCancellationToken);
        };

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, role, cancellationToken);
        var native = await NativeIdentityAsync(
            host,
            table,
            wantedValues,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        var other = await NativeIdentityAsync(
            host,
            table,
            otherValues,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(interference.Injected);
        Assert.Null(interference.Duplicate);
        Assert.Equal(2L, count);
        Assert.NotEqual(other, id);
        Assert.Equal(native, id);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_TheSameCanonicalValuesInAnotherRealScope_NeverSupplyThisScopesCompactId(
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
        ulong otherId;
        ulong otherGeneration;
        var otherBinding = CreateBinding(host, named, new ScopeKey(2, 11, 8));

        await using (var otherTransaction = await host.Database.BeginTransactionAsync(cancellationToken))
        {
            var otherExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var otherFacts = new MySqlGraphMutationBoundary();
            await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
                otherBinding,
                otherExecution,
                otherFacts,
                cancellationToken);

            using var otherProtection = await MySqlGraphWriteProtection.BootstrapAsync(
                otherFrame,
                otherBinding,
                new ScopeKey(2, 11, 8),
                cancellationToken);

            var otherSource = Source(otherBinding.Descriptor, original);
            using var otherRoot = MySqlGraphWriterSourceQuery.BindScope(
                otherFrame,
                otherSource,
                otherProtection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var otherRows = await otherRoot.ReadAsync(otherExecution, 8, cancellationToken);
            otherGeneration = otherProtection.GenerationState.TargetGeneration!.Value;
            otherId = await ResolveAsync(
                otherProtection,
                otherGeneration,
                otherSource,
                otherRoot,
                Assert
                    .IsType<MySqlGraphRows<object?[]>>(otherRows)[0],
                cancellationToken);

            await otherFrame.CompleteAsync(cancellationToken);

            // WHY: Close the other Graph frame before explicitly committing its unrelated unvalidated target for the
            // contamination control.
            // ReSharper disable once DisposeOnUsingVariable
            await otherFrame.DisposeAsync();

            // WHY: This is an explicit fixture Host commit of an unvalidated target, not a Graph
            // coverage/rebuild receipt. Its unrelated in-progress scope must not authorize this one.
            await otherTransaction.CommitAsync(cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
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

        var table = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == Role(original));
        var expected = NativeMapValues(
            binding.Descriptor,
            original,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row);

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var native = await NativeIdentityAsync(
            host,
            table,
            expected,
            original
                ? "Original"
                : "Node",
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(otherGeneration, protection.GenerationState.TargetGeneration);
        Assert.True(otherId > 0);
        Assert.True(id > 0);
        Assert.NotEqual(otherId, id);
        Assert.Equal(native, id);
        Assert.Equal(2L, count);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
