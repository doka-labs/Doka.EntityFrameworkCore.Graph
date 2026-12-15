namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ActualNativeAllocation_PreservesValuesAboveTheSignedLongRange(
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
        var binding = CreateBinding(host, named);
        var role = Role(original);
        var generated = original
            ? "Original"
            : "Node";

        // WHY: This owned fixture DDL precedes the Host transaction. Product code performs no
        // reseed/DDL, and a native-generated value is read back rather than fabricated in the test.
        await ExecuteAsync(
            host,
            $$"""ALTER TABLE {{Table(host, binding.Descriptor, role)}} AUTO_INCREMENT = 9223372036854775808""",
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var native = await UnsignedAsync(
            host,
            $$"""SELECT `{{generated}}` FROM {{Table(host, binding.Descriptor, role)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > long.MaxValue);
        Assert.Equal(native, id);
        Assert.Equal(9223372036854775808UL, native);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_AnExhaustedNativeAllocator_FailsWithoutWrappingOrReseeding(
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
        var binding = CreateBinding(host, named);
        var role = Role(original);
        await ExecuteAsync(
            host,
            $$"""ALTER TABLE {{Table(host, binding.Descriptor, role)}} AUTO_INCREMENT = 18446744073709551615""",
            [],
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
        var count = await CountAsync(host, binding.Descriptor, role, cancellationToken);

        // Assert
        Assert.Equal(
            MySqlErrorCode.AutoIncrementReadFailed,
            Assert.IsType<MySqlException>(failure)
                .ErrorCode);

        Assert.Equal(0L, count);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("ALTER ", StringComparison.OrdinalIgnoreCase));

        Assert.Same(failure, facts.PrimaryFailure);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARealExplicitZeroMap_IsNeverPublishedAsAUsableCompactIdentity(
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

        var generated = original
            ? "Original"
            : "Node";

        var role = Role(original);
        var map = binding.Descriptor.Adjacency!.Tables.Single(table => table.Role == role);
        var mode = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);
        var mapping = host
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        Exception? failure = null;
        Exception? rejected = null;
        var actualZero = -1L;
        NativeCommandObservation[] commands = [];

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, IncludeNoAutoValueOnZero(mode), false)],
                cancellationToken);

            var values = NativeMapValues(
                binding.Descriptor,
                original,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row);

            values[generated] = 0UL;
            await NativeInsertAsync(host, map, values, cancellationToken);
            actualZero = await ScalarAsync(
                host,
                $$"""SELECT COUNT(*) FROM {{Table(host, binding.Descriptor, role)}} WHERE `{{generated}}` = 0""",
                cancellationToken);

            using var observation = database.Probe.Observe();

            // Act
            rejected = await Record.ExceptionAsync(async () =>
            {
                await ResolveAsync(
                    protection,
                    protection.GenerationState.TargetGeneration!.Value,
                    source,
                    root,
                    row,
                    cancellationToken);
            });

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
            await frame.CompensateAsync(rejected!, cancellationToken);

            // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts,
            // failure disposition and zero retained ownership.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            await ExecuteAsync(
                host,
                "SET SESSION sql_mode = @mode",
                [new MySqlGraphParameter("mode", mapping, mode, false)],
                CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
        var restored = await StringAsync(host, "SELECT @@SESSION.sql_mode", cancellationToken);

        // Assert
        Assert.Equal(1L, actualZero);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Contains("positive", rejected.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(mode, restored);
        Assert.Same(rejected, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_APrimaryCompactReadCancellation_KeepsItsIdentityBeforeLaterDisposalFailure(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var primary = new OperationCanceledException("The owned compact read was interrupted.", canceled.Token);
        var cleanup = new InvalidOperationException("The owned compact reader cleanup failed after native disposal.");
        var fault = new ReaderFault(primary, cleanup);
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

        // WHY: The interceptor matches the native point-read prefix verbatim; SELECT and FROM share one line.
        fault.ReadPrefix = $$"""
            SELECT `{{(original ? "Original" : "Node")}}` FROM {{Table(host, binding.Descriptor, Role(original))}}
            """;

        fault.Enabled = true;

        var retainedBefore = execution.RetainedRecords;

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

        var observed = failure
            ?? throw new InvalidOperationException("The armed compact-reader fault did not interrupt the point read.");

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(primary);
        var beforeCompensation = facts.PrimaryFailure;
        var nativeStillUsable = await ScalarAsync(host, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(observed, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Same(primary, failure);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Null(beforeCompensation);
        Assert.Null(beforePublisher);
        var secondary = Assert.Single(secondaries);
        Assert.Same(cleanup, secondary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(
            Assert.IsType<FaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(1L, nativeStillUsable);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
