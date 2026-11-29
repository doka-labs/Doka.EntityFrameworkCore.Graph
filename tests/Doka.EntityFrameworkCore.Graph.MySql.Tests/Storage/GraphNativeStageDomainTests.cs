namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires actual temporary images, original metadata and borrowed source lifetimes.</summary>
public sealed class GraphNativeStageDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeStageDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses actual source families whose distinct wire and producer paths need native qualification.</summary>
    public static TheoryData<string, string> SourceProfiles => Cases(["varchar", "enum", "binary", "timestamp"]);

    /// <summary>Uses genuine native metadata completion, cleanup and callback schedules.</summary>
    public static TheoryData<string, string> Faults => Cases(
        ["wrapped", "suppressed", "rewrite", "dispose-source", "cancel", "cleanup"]);

    /// <summary>Cannot transfer schema authority through another actual owner or property reference.</summary>
    public static TheoryData<string, string> Lifetimes => Cases(
        ["frame", "binding", "layout", "field", "source-disposed", "table-disposed", "domains-disposed", "rollback"]);

    private static TheoryData<string, string> Cases(
        string[] modes
    )
    {
        var cases = new TheoryData<string, string>();
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var mode in modes)
            {
                cases.Add(target.Alias, mode);
            }
        }

        return cases;
    }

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

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        var stage = Assert.IsType<MySqlGraphNativeColumnFacts.StageDomains>(domains);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                == $$"""SHOW FULL COLUMNS FROM {{stage.Table.Address}}""");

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
                command => command.Sql.StartsWith(
                        "CREATE TEMPORARY TABLE ",
                        StringComparison.Ordinal)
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
                command => command.Sql.StartsWith(
                    "SHOW FULL COLUMNS FROM ",
                    StringComparison.Ordinal));
        }

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SHOW INDEX FROM ",
                StringComparison.Ordinal));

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

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Checks exact actual owners after successful qualification rather than caller shape flags.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_StageDomains_RejectForeignPropertiesOrRevokedActualOwners(
        string target,
        string mode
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

        using var domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
            frame,
            binding,
            layout,
            source,
            workspace,
            "lifetime",
            cancellationToken);

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var otherBinding = GraphBinding.Create(otherContext, typeof(StageGraph<string>));
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        // Act
        if (mode is "source-disposed")
        {
            // WHY: Source is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            source.Dispose();
        }

        if (mode is "table-disposed")
        {
            domains.Table.Dispose();
        }

        if (mode is "domains-disposed")
        {
            // WHY: Domains is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            domains.Dispose();
        }

        if (mode is "rollback")
        {
            await workspace.CleanupAsync(cancellationToken);
            await frame.CompensateAsync(
                new InvalidOperationException("Controlled stage compensation."),
                cancellationToken);
        }

        // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => domains.RequireField(
            mode is "frame"

                // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                ? otherFrame

                // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                : frame,
            mode is "binding"
                ? otherBinding
                : binding,

            // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            domains.Table,
            mode is "layout"
                ? Layout(binding)
                : layout,
            layout.Fields[0].Origin,
            mode is "field"
                ? layout.Fields[^1].Carrier
                : layout.Fields[0].Carrier));

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Domains and source is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        domains.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (if (mode is not "rollback"));
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (mode is not "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        Assert.NotNull(failure);
        if (mode.EndsWith("disposed", StringComparison.Ordinal))
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else if (mode is "field")
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);
        }
        else if (mode is not "rollback")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
    }

    /// <summary>A genuine CREATE receipt cannot certify a different field and index image.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadStageAsync_OwnedWrong_CreateImageNeverSuppliesStagedFieldPermission(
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

        var wrong = await workspace.CreateRoleAsync("wrong", "`Only` BIGINT NOT NULL", cancellationToken);
        using var table = MySqlGraphObservedTable.FromTemporary(frame, binding, wrong);
        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.ReadStageAsync(
                frame,
                binding,
                table,
                layout,
                source,
                cancellationToken);
        });

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The wrong image qualified."),
            cancellationToken);

        // Assert
        Assert.Null(domains);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SHOW ",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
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
            command => command.Sql.StartsWith(
                "CREATE ",
                StringComparison.Ordinal));

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static GraphObservedRelationLayout Layout(
        GraphBinding binding
    )
    {
        var dependent = binding.Descriptor.Sources.Single(source => source.SourceKey is not null);

        return GraphWorksetDescriptor.ObservedLayout(binding.Descriptor, dependent, dependent.SourceKey!);
    }

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphObservedRelationLayout layout,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            layout.Source,
            range.RequireLocator(frame, layout.Source.Metadata),
            layout
                .Fields
                .Select(field => field.Origin)
                .ToArray(),
            cancellationToken);
    }

    private static Type GraphType(
        string profile
    ) => profile switch
    {
        "binary" => typeof(StageGraph<byte[]>),
        "timestamp" => typeof(StageGraph<DateTime>),
        _ => typeof(StageGraph<string>),
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        if (profile is "binary")
        {
            Configure<byte[]>(model, "varbinary(16)");
        }
        else if (profile is "timestamp")
        {
            Configure<DateTime>(model, "timestamp(6)");
        }
        else
        {
            Configure<string>(
                model,
                profile is "enum"
                    ? "enum('a','\u00e9','z')"
                    : "varchar(32)");
        }
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        string columnType
    )
        where TKey : notnull
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<StageNode<TKey>>()
            .ToTable("StageDomainNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StageNode<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StageNode<TKey>>()
            .Property(row => row.Value)
            .HasColumnType(columnType)
            .IsRequired();

        model
            .Entity<StageEdge<TKey>>()
            .ToTable("StageDomainEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<StageEdge<TKey>>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<StageEdge<TKey>>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<StageEdge<TKey>>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<StageGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("stage.native.domains")
                .IsDirected()
                .FixedInstance(7L);

            graph.HostNodes<StageNode<TKey>>(source => source.HasNodeKey(row => row.Value));
            graph.Edges<StageEdge<TKey>>(source => source
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));
        });
    }

    /// <summary>Declares an actual principal canonical family for native stage observation.</summary>
    public sealed class StageGraph<TKey> : GraphAccess<long, TKey>
        where TKey : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class StageNode<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public required TKey Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class StageEdge<TKey> : INativeHostEntity
        where TKey : notnull
    {
        public long Id { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public required StageNode<TKey> From { get; set; }
        public required StageNode<TKey> To { get; set; }
    }

    private sealed class StageFault
        : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly Exception _cleanup;
        private readonly string _mode;

        public StageFault(
            string mode,
            CancellationTokenSource cancellation,
            Exception cleanup
        )
        {
            _mode = mode;
            _cancellation = cancellation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal Action? DisposeSource { get; set; }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _mode is "rewrite")
            {
                Entered = true;
                result.CommandText += " WHERE Field='missing'";
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command)
                && _mode is "suppressed")
            {
                Entered = true;

                return ValueTask.FromResult(
                    InterceptionResult<DbDataReader>.SuppressWithResult(
                        new DataTable().CreateDataReader()));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            Entered = true;
            if (_mode is "dispose-source")
            {
                DisposeSource?.Invoke();
            }

            if (_mode is "cancel")
            {
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(
                _mode is "wrapped" or "cleanup"
                    ? new ForgedMetadataReader(
                        result,
                        _mode is "cleanup"
                            ? _cleanup
                            : null)
                    : result);
        }
    }

    private sealed class ForgedMetadataReader : ForwardingDbDataReader
    {
        private readonly Exception? _cleanup;

        public ForgedMetadataReader(
            DbDataReader inner,
            Exception? cleanup
        )
            : base(inner)
        {
            _cleanup = cleanup;
        }

        public override string GetString(
            int ordinal
        ) => "forged native metadata";

        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();
            if (_cleanup is not null)
            {
                throw _cleanup;
            }
        }
    }
}
