namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires genuine input dictionary metadata and preserves unproved original comparison contexts.</summary>
public sealed class GraphNativeOwnerInputDomainTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<EncodingCalls?> s_calls = new();
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeOwnerInputDomainTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Includes proven wide carriers and actual constant-sensitive or unproved native contexts.</summary>
    public static TheoryData<string, string> Profiles => Cases(
    [
        "text", "binary", "decimal", "integer", "unsigned",
        "tiny", "year", "float", "null",
    ]);

    /// <summary>Uses original native metadata through adversarial Host callbacks and owned cleanup.</summary>
    public static TheoryData<string, string> Faults => Cases(
    [
        "wrapped", "suppressed", "rewrite", "cancel",
        "dispose-input", "dispose-columns", "cleanup",
    ]);

    /// <summary>Revokes forward use through actual foreign or completed lifetimes.</summary>
    public static TheoryData<string, string> Lifetimes => Cases(
    [
        "frame", "binding", "input", "columns",
        "workspace", "domain", "rollback",
    ]);

    /// <summary>Uses the selected original native profiles.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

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

    /// <summary>Uses actual fields, original parameters and separately observed dictionary storage.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task CreateTemporaryAsync_QualifiedDictionaryOrOriginalRoute_PreservesOnceBoundComparison(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        await using (var seed = Assert
            .IsType<MySqlConnection>(context.Database.GetDbConnection())
            .CreateCommand())
        {
            seed.CommandText = $$"""
                INSERT INTO {{table.Address}} (`Id`,{{table.Column(property)}}) VALUES (1,@owner)
                """;

            seed.Parameters.Add(new MySqlParameter("@owner", Seed(profile)));
            await seed.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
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
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        var calls = new EncodingCalls();
        s_calls.Value = calls;
        var firstPart = profile switch
        {
            "year" => 24L,
            "integer" => long.MaxValue,
            _ => 1L,
        };

        var firstKey = new SimpleEdgeKey<long>(firstPart, 999, EdgeKind.Undirected);
        var secondKey = new SimpleEdgeKey<long>(
            profile == "year"
                ? 69
                : 2,
            999,
            EdgeKind.Undirected);

        using var first = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(firstKey),
            cancellationToken);

        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                frame,
                binding,
                first,
                columns,
                workspace,
                "input",
                cancellationToken);

            Assert.Equal(1, calls.Count);
            using var second = MySqlGraphOwnerImageInput.Bind(
                frame,
                binding,
                source,
                role,
                GraphSourceKey.Of(secondKey),
                cancellationToken);

            Assert.Equal(2, calls.Count);
            var original = await CountAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                first.Parameter("value"),
                cancellationToken);

            var replay = await CountAsync(
                context,
                $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                domain.Parameter(first, "value"),
                cancellationToken);

            Assert.Equal(original, replay);
            var native = first.CreateParameter("diagnostic");
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        profile,
                        original,
                        replay,
                        route = domain.Route(first),
                        nativeType = native.MySqlDbType,
                        valueType = native.Value?.GetType()
                            .FullName,
                        native.Value,
                        native.Size,
                        native.Precision,
                        native.Scale,
                        native.IsNullable,
                    }));

            var expectedRoute = !database.Target.IsMariaDb || profile is "year" or "float" or "null" or "decimal"
                ? MySqlGraphNativeColumnFacts.ComparisonRoute.OriginalParameter
                : MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary;

            Assert.Equal(expectedRoute, domain.Route(first));
            Assert.Equal(expectedRoute, domain.Route(second));
            if (expectedRoute is MySqlGraphNativeColumnFacts.ComparisonRoute.Dictionary)
            {
                var actual = Assert.IsType<MySqlGraphTemporaryWorkspace.Table>(domain.Table);
                var sequence = binding.Descriptor.Workset.ObservedOperationalFields()
                    .Sequence;

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""
                    INSERT INTO {{actual.Address}} ({{domain.SequenceColumn}},{{domain.InputColumn}})
                    VALUES (@sequence,@value)
                    """,
                    [
                        new MySqlGraphParameter("sequence", sequence.GetRelationalTypeMapping(), 1L, false),
                        domain.Parameter(first, "value"),
                    ],
                    null,
                    cancellationToken);

                Assert.Equal(0L, await CountAsync(context, "SHOW COUNT(*) WARNINGS", null, cancellationToken));
                var staged = await CountAsync(
                    context,
                    $$"""
                    SELECT COUNT(*) FROM {{actual.Address}} d
                    JOIN {{table.Address}} c ON {{table.Column(property, "c")}}=d.{{domain.InputColumn}}
                    """,
                    null,
                    cancellationToken);

                Assert.Equal(original, staged);
                var secondOriginal = await CountAsync(
                    context,
                    $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Column(property)}}=@value""",
                    second.Parameter("value"),
                    cancellationToken);

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""DELETE FROM {{actual.Address}}""",
                    null,
                    null,
                    cancellationToken);

                await MySqlGraphCommand.ExecuteWorkspaceAsync(
                    frame,
                    $$"""
                    INSERT INTO {{actual.Address}} ({{domain.SequenceColumn}},{{domain.InputColumn}})
                    VALUES (@sequence,@value)
                    """,
                    [
                        new MySqlGraphParameter("sequence", sequence.GetRelationalTypeMapping(), 2L, false),
                        domain.Parameter(second, "value"),
                    ],
                    null,
                    cancellationToken);

                Assert.Equal(0L, await CountAsync(context, "SHOW COUNT(*) WARNINGS", null, cancellationToken));
                var secondStaged = await CountAsync(
                    context,
                    $$"""
                    SELECT COUNT(*) FROM {{actual.Address}} d
                    JOIN {{table.Address}} c ON {{table.Column(property, "c")}}=d.{{domain.InputColumn}}
                    """,
                    null,
                    cancellationToken);

                Assert.Equal(secondOriginal, secondStaged);
            }
            else
            {
                Assert.Null(domain.Table);
                Assert.DoesNotContain(
                    database.Probe.Commands,
                    command => command.Sql.StartsWith(
                        "CREATE ",
                        StringComparison.Ordinal));

                if (profile == "year")
                {
                    Assert.Equal(1L, original);
                }

                if (profile == "decimal")
                {
                    // WHY: MariaDB rounds this constant predicate to the stored scale; MySQL compares
                    // the original fraction. Neither engine may be changed by dictionary promotion.
                    Assert.Equal(
                        database.Target.IsMariaDb
                            ? 1L
                            : 0L,
                        original);
                }

                if (profile == "null")
                {
                    Assert.Equal(
                        DBNull.Value,
                        first.CreateParameter("nativeNull")
                            .Value);

                    Assert.Equal(0L, original);
                }
            }

            Assert.Equal(2, calls.Count);
            domain.RequireCurrent(frame, binding, source, role);
        }
        finally
        {
            await workspace.CleanupAsync(cancellationToken);
            domain?.Dispose();
            s_calls.Value = null;
        }

        // WHY: Release first, columns and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Protects dictionary or source-catalog observation against changed, canceled or dead input.</summary>
    [Theory]
    [MemberData(nameof(Faults))]
    public async Task ColumnsAsync_ComparisonMetadata_UsesOriginalReaderAndPreservesFailure(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var cleanup = new InvalidOperationException("The actual dictionary Host reader failed during cleanup.");
        var fault = new MetadataFault(mode, operation, cleanup);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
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
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        fault.DisposeInput = input.Dispose;
        fault.DisposeColumns = columns.Dispose;
        fault.Armed = true;
        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (!database.Target.IsMariaDb)
            {
                // WHY: MySQL keeps original parameters and dispatches no dictionary metadata.
                // Exercise its real source-catalog observer while the original input/columns are borrowed.
                using var refreshed = await ColumnsAsync(frame, binding, source, property, range, operation.Token);
            }

            domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                frame,
                binding,
                input,
                columns,
                workspace,
                "fault",
                operation.Token);
        });

        using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
        await workspace.CleanupAsync(cleanupClock.Token);
        domain?.Dispose();

        // WHY: Release input, columns and range before the following parent proof/frame finalization (if (failure is
        // null)); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (failure is null)
        {
            await frame.CompleteAsync(cleanupClock.Token);
        }
        else
        {
            await frame.CompensateAsync(failure, cleanupClock.Token);
        }

        // Assert
        Assert.True(fault.Entered);
        if (mode == "wrapped")
        {
            Assert.Null(failure);
            Assert.NotNull(domain);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(domain);
            if (mode == "cleanup")
            {
                Assert.Same(cleanup, failure);
            }
            else if (mode == "cancel")
            {
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            }
            else if (mode is "dispose-input" or "dispose-columns")
            {
                Assert.IsType<ObjectDisposedException>(failure);
            }
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Requires the actual source facts, table and input lifetime after successful qualification.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_ComparisonDomain_RespectsForeignOrRevokedOwnersAndActualWorkspaceDependence(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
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
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        using var domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
            frame,
            binding,
            input,
            columns,
            workspace,
            "lifetime",
            cancellationToken);

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherBinding = GraphBinding.Create(otherContext, typeof(InputDomainGraph));
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        // Act
        if (mode == "input")
        {
            // WHY: Input is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            input.Dispose();
        }

        if (mode == "columns")
        {
            // WHY: Columns is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            columns.Dispose();
        }

        if (mode == "workspace")
        {
            await workspace.CleanupAsync(cancellationToken);
        }

        if (mode == "domain")
        {
            // WHY: Domain is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            domain.Dispose();
        }

        if (mode == "rollback")
        {
            await workspace.CleanupAsync(cancellationToken);
            await frame.CompensateAsync(
                new InvalidOperationException("Controlled comparison completion."),
                cancellationToken);
        }

        MySqlGraphNativeColumnFacts.ComparisonRoute? actualRoute = null;
        var failure = Record.Exception(() =>
        {
            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            domain.RequireCurrent(
                mode == "frame"

                    // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    ? otherFrame

                    // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    : frame,
                mode == "binding"
                    ? otherBinding
                    : binding,
                source,
                role);

            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            _ = domain.Parameter(

                // WHY: This immediate rejection check intentionally submits the expired or foreign input witness.
                // ReSharper disable once AccessToDisposedClosure
                input,
                "value");

            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            actualRoute = domain.Route(

                // WHY: Record.Exception completes this route check before the outer input owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                input);
        });

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Domain, input and columns is explicitly released at the selected test transition and again on the
        // final cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        domain.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (if (mode != "rollback"));
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (mode != "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        if (mode == "workspace"
            && !database.Target.IsMariaDb)
        {
            // WHY: Original-parameter comparison owns no scratch table and survives unrelated workspace cleanup.
            Assert.Null(failure);
            Assert.Equal(MySqlGraphNativeColumnFacts.ComparisonRoute.OriginalParameter, actualRoute);
            Assert.Null(domain.Table);
        }
        else
        {
            Assert.NotNull(failure);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Reserves the comparison plan before cloning or creating a native dictionary.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CreateTemporaryAsync_FullRetainedBudget_NeverDispatchesDictionaryCreate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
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
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        var filler = 4096L - execution.RetainedRecords!.Value;
        execution.Retain(filler);
        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;
        Exception? failure;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                    frame,
                    binding,
                    input,
                    columns,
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

        // WHY: Release input, columns and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The full budget was ignored."),
            cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Null(domain);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "CREATE ",
                StringComparison.Ordinal));

        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static GraphSourceDescriptor Source(
        GraphBinding binding
    ) => binding.Descriptor.Sources
        .Single(source => source.Metadata.ClrType == typeof(InputWindow));

    private static async ValueTask<MySqlGraphNativeColumnFacts.ProtectedColumns> ColumnsAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor source,
        IProperty property,
        MySqlGraphPhysicalSource.Range range,
        CancellationToken cancellationToken
    )
    {
        using var observation = frame.BeginNativeScalarObservation(cancellationToken);

        return await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
            frame,
            observation,
            binding,
            source,
            range.RequireLocator(frame, source.Metadata),
            [property],
            cancellationToken);
    }

    private static async Task<long> CountAsync(
        NativeContext context,
        string sql,
        MySqlGraphParameter? parameter,
        CancellationToken cancellationToken
    )
    {
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await using var command = connection.CreateCommand();
        command.Transaction = Assert.IsType<MySqlTransaction>(context.Database.CurrentTransaction!.GetDbTransaction());
        command.CommandText = sql;
        if (parameter is { } input)
        {
            command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, input));
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.True(await native.ReadAsync(cancellationToken));
        var count = native.GetInt64(0);
        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return count;
    }

    private static object Seed(
        string profile
    ) => profile switch
    {
        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        "binary" => new byte[] { 65, 0, 66 },
        "decimal" => 1.12m,
        "integer" => 2L,
        "unsigned" => 2UL,
        "tiny" => 2,
        "year" => 2024,
        "float" => 0.1f,
        _ => "ALPHA",
    };

    private static void Configure(
        ModelBuilder model,
        string profile
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<InputNode>()
            .ToTable("DomainInputNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputEdge>()
            .ToTable("DomainInputEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<InputWindow>()
            .ToTable("DomainInputWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<InputWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var property = model
            .Entity<InputWindow>()
            .Property(row => row.Owner);

        if (profile == "binary")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, byte[]>(
                        value => EncodeBytes(value),
                        value => Decode()))
                .HasMaxLength(96);
        }
        else if (profile == "decimal")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, decimal>(
                        value => EncodeDecimal(value),
                        value => Decode()))
                .HasColumnType("decimal(10,2)");
        }
        else if (profile == "integer")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, long>(
                        value => EncodeInteger(value),
                        value => Decode()))
                .HasColumnType("bigint");
        }
        else if (profile == "unsigned")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, ulong>(
                        value => EncodeUnsigned(value),
                        value => Decode()))
                .HasColumnType("bigint unsigned");
        }
        else if (profile == "tiny")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, bool>(
                        value => EncodeBoolean(value),
                        value => Decode()))
                .HasColumnType("tinyint(1)");
        }
        else if (profile == "year")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, short>(
                        value => EncodeYear(value),
                        value => Decode()))
                .HasColumnType("year");
        }
        else if (profile == "float")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, float>(
                        value => EncodeFloat(value),
                        value => Decode()))
                .HasColumnType("float");
        }
        else if (profile == "null")
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, string?>(
                        value => EncodeNull(value),
                        value => Decode()))
                .HasMaxLength(96);
        }
        else
        {
            property
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<long>, string>(
                        value => EncodeText(value),
                        value => Decode()))
                .HasMaxLength(96);
        }

        model.HasGraph<InputDomainGraph>(graph =>
        {
            graph
                .IsUndirected()
                .FixedInstance(7L);

            graph.HostNodes<InputNode>(node => node.HasNodeKey(row => row.Id));
            graph.Edges<InputEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<InputWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static void Encoded()
    {
        if (s_calls.Value is { } calls)
        {
            calls.Count++;
        }
    }

    private static string EncodeText(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? "Alpha"
            : "alpha";
    }

    // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
    // ReSharper disable UnusedParameter.Local
    private static byte[] EncodeBytes(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        return [65, 0, 66];
    }

    // ReSharper restore UnusedParameter.Local

    private static decimal EncodeDecimal(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? 1.123m
            : 1.12m;
    }

    private static long EncodeInteger(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First;
    }

    private static ulong EncodeUnsigned(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return value.First == 1
            ? ulong.MaxValue
            : 2UL;
    }

    // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
    // ReSharper disable UnusedParameter.Local
    private static bool EncodeBoolean(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return true;
    }

    // ReSharper restore UnusedParameter.Local

    private static short EncodeYear(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return checked((short)value.First);
    }

    // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
    // ReSharper disable UnusedParameter.Local
    private static float EncodeFloat(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return 0.1f;
    }

    // ReSharper restore UnusedParameter.Local

    // WHY: The converter expression passes its input here; this test encoder deliberately returns a fixed value.
    // ReSharper disable UnusedParameter.Local
    private static string? EncodeNull(
        SimpleEdgeKey<long> value
    )
    {
        Encoded();

        return null;
    }

    // ReSharper restore UnusedParameter.Local

    private static SimpleEdgeKey<long> Decode() => new(1, 2, EdgeKind.Undirected);

    private sealed class EncodingCalls
    {
        internal int Count { get; set; }
    }

    /// <summary>Declares a real whole-key child owner with the actual mapped native scalar profile.</summary>
    public sealed class InputDomainGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputNode : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputEdge : INativeHostEntity
    {
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InputWindow : INativeHostEntity
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    private sealed class MetadataFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly string _mode;
        private readonly CancellationTokenSource _operation;

        public MetadataFault(
            string mode,
            CancellationTokenSource operation,
            Exception cleanup
        )
        {
            _mode = mode;
            _operation = operation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal Action? DisposeInput { get; set; }
        internal Action? DisposeColumns { get; set; }

        private bool Matches(
            DbCommand command
        ) => Armed
            && (command.CommandText.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal)
                || command.CommandText.Contains(
                    "INNER JOIN information_schema.COLUMNS AS c ",
                    StringComparison.Ordinal));

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _mode == "rewrite")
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
                && _mode == "suppressed")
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
            if (_mode == "cancel")
            {
                _operation.Cancel();
            }

            if (_mode == "dispose-input")
            {
                DisposeInput?.Invoke();
            }

            if (_mode == "dispose-columns")
            {
                DisposeColumns?.Invoke();
            }

            return ValueTask.FromResult(
                _mode is "wrapped" or "cleanup"
                    ? new ForgedReader(
                        result,
                        _mode == "cleanup"
                            ? _cleanup
                            : null)
                    : result);
        }
    }

    private sealed class ForgedReader : ForwardingDbDataReader
    {
        private readonly Exception? _cleanup;

        public ForgedReader(
            DbDataReader inner,
            Exception? cleanup
        )
            : base(inner)
        {
            _cleanup = cleanup;
        }

        public override string GetString(
            int ordinal
        ) => "Host fabricated dictionary metadata";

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
