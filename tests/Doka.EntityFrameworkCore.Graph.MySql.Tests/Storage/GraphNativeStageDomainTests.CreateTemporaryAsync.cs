namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeStageDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Observes every actual field and full index before returning a current copied-domain witness.</summary>
    [Theory]
    [MemberData(nameof(SourceProfiles))]
    public async Task CreateTemporaryAsync_ActualCreatedStage_HasItsOwnDomainsAndCompleteNativeIndexes(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, profile),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, GraphType(profile));
        var layout = Layout(binding);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                frame,
                binding,
                layout,
                source,
                workspace,
                "qualified",
                cancellationToken);

            domains.RequireCurrent(frame, binding, domains.Table, layout);
            var layoutFields = layout.Fields;

            // WHY: Verify temporary native domains in the declared staged field order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layoutFields.Count; fieldIndex++)
            {
                var field = layoutFields[fieldIndex];
                var actual = domains.RequireField(frame, binding, domains.Table, layout, field.Origin, field.Carrier);
                var original = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
                Assert.NotSame(original, actual);
                Assert.True(MySqlGraphNativeColumnFacts.SameRepresentation(original, actual));
                Assert.Equal(original.Nullable, actual.Nullable);
                Assert.Equal(original.Length, actual.Length);
                Assert.Equal(original.Precision, actual.Precision);
                Assert.Equal(original.Scale, actual.Scale);
                Assert.Equal(original.TimePrecision, actual.TimePrecision);
                if (original.NativeFiniteMemberHex is not null)
                {
                    Assert.Equal(original.FiniteMembers, actual.FiniteMembers);
                    Assert.Equal(original.NativeFiniteMemberHex, actual.NativeFiniteMemberHex);
                    Assert.NotSame(original.NativeFiniteMemberHex, actual.NativeFiniteMemberHex);
                }
            }
        }
        finally
        {
            await workspace.CleanupAsync(cancellationToken);
            domains?.Dispose();
        }

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        var stage = Assert.IsType<MySqlGraphNativeColumnFacts.StageDomains>(domains);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql == $$"""SHOW FULL COLUMNS FROM {{stage.Table.Address}}""");

        var maria = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target)
            .IsMariaDb;

        if (profile is "enum"
            && !maria)
        {
            // WHY: MySQL observes finite members through a second, genuinely created CTAS table.
            var finite = Assert.Single(
                database.Probe.Commands,
                command => command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal)
                    && command.Sql.Contains(" AS SELECT ", StringComparison.Ordinal));

            Assert.Contains($$"""FROM {{stage.Table.Address}} LIMIT 0""", finite.Sql, StringComparison.Ordinal);
            Assert.Equal(
                2,
                database.Probe.Commands.Count(command => command.Sql.StartsWith(
                    "SHOW FULL COLUMNS FROM ",
                    StringComparison.Ordinal)));
        }
        else
        {
            Assert.Single(
                database.Probe.Commands,
                command => command.Sql.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal));
        }

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith("SHOW INDEX FROM ", StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Uses original native values through wrappers and publishes no witness after actual failure.</summary>
    [Theory]
    [MemberData(nameof(Faults))]
    public async Task CreateTemporaryAsync_StageMetadata_PreservesOriginalValuesPrimaryAndCleanup(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "enum"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var cleanup = new InvalidOperationException("The controlled original stage owner failed during cleanup.");
        var fault = new StageFault(mode, operation, cleanup);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(StageGraph<string>));
        var layout = Layout(binding);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            operation.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        fault.DisposeSource = source.Dispose;
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                frame,
                binding,
                layout,
                source,
                workspace,
                "fault",
                operation.Token);
        });

        await workspace.CleanupAsync(cancellationToken);
        domains?.Dispose();

        // WHY: Release source and range before the following parent proof/frame finalization (if (failure is null));
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.True(fault.Entered);
        AssertStageOutcome(mode, failure, domains, cleanup);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static void AssertStageOutcome(
        string mode,
        Exception? failure,
        MySqlGraphNativeColumnFacts.StageDomains? domains,
        InvalidOperationException cleanup
    )
    {
        if (mode is "wrapped")
        {
            Assert.Null(failure);
            Assert.NotNull(domains);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(domains);
            if (mode is "cleanup")
            {
                Assert.Same(cleanup, failure);
            }
            else if (mode is "cancel")
            {
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            }
            else if (mode is "dispose-source")
            {
                Assert.IsType<ObjectDisposedException>(failure);
            }
        }
    }

    /// <summary>Requires the stage profile budget before CREATE without dispatching scratch effects.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateTemporaryAsync_StageProfileBudget_IsRequiredBeforeAnyTemporaryCreate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(StageGraph<string>));
        var layout = Layout(binding);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        var filler = 64L - execution.RetainedRecords!.Value;
        execution.Retain(filler);
        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        Exception? failure;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                    frame,
                    binding,
                    layout,
                    source,
                    workspace,
                    "budget",
                    cancellationToken);
            });
        }
        finally
        {
            execution.Release(filler);
        }

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The full budget was ignored."),
            cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Null(domains);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("CREATE ", StringComparison.Ordinal));

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
