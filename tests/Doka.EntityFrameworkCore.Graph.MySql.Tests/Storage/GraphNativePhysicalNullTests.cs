namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves genuine native NULL independently of the physical scalar transport profile.</summary>
public sealed class GraphNativePhysicalNullTests
{
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePhysicalNullTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses an exact integral tinyint carrier and a scalar without a raw projection.</summary>
    public static TheoryData<string, string> Columns => Cases("Flag", "Time");

    /// <summary>Exercises the actual property, frame, page and held-range owners.</summary>
    public static TheoryData<string, string> Owners => Cases("property", "frame", "page", "range");

    /// <summary>
    /// Retains native NULL while proving supported tinyint transport and rejecting unsupported datetime.
    /// </summary>
    [Theory]
    [MemberData(nameof(Columns))]
    public async Task AcquireAsync_UnsupportedNativeNullAndNonNull_RemainDistinct(
        string target,
        string column
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(NullRow))!;
        var property = metadata.FindProperty(column)!;
        var nulls = new List<bool>();
        var transports = new List<Exception?>();
        var values = new List<long?>();
        using var observation = database.Probe.Observe();

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var cursor = range.OpenCursor([property]))
        {
            while (await cursor.ReadAsync(1, cancellationToken) is { } page)
            {
                using (page)
                {
                    nulls.Add(page.IsNull(0, property, frame));
                    MySqlGraphPhysicalSource.ProviderOperand? operand = null;

                    // WHY: Record.Exception invokes this delegate synchronously; the assigned operand is consumed
                    // only after it returns.
                    // ReSharper disable once AccessToModifiedClosure
                    var failure = Record.Exception(() => operand = page.ReadProviderOperand(0, property));
                    transports.Add(failure);

                    if (column is "Flag")
                    {
                        Assert.Null(failure);
                        Assert.NotNull(operand);
                        Assert.Equal(nulls[^1], operand.IsNull(frame));
                        await using var command = frame.Lease.NativeConnection.CreateCommand();
                        command.Transaction = Assert.IsType<MySqlTransaction>(frame.Lease.NativeTransaction);
                        command.CommandText = """
                        SELECT CAST(`Flag` AS SIGNED), @nativeFlag, (`Flag` <=> @nativeFlag)
                        FROM `PhysicalNulls` WHERE `Id` = @nativeRow
                        """;

                        command.Parameters.Add(
                            MySqlGraphCommand.BindNativeParameter(
                                command,
                                operand.Parameter(property, "nativeFlag")));

                        var id = metadata.FindProperty(nameof(NullRow.Id))!;
                        command.Parameters.Add(
                            MySqlGraphCommand.BindNativeParameter(
                                command,
                                page
                                    .ReadProviderOperand(0, id)
                                    .Parameter(id, "nativeRow")));

                        await using var native = Assert.IsType<MySqlDataReader>(
                            await command.ExecuteReaderAsync(cancellationToken));

                        Assert.True(await native.ReadAsync(cancellationToken));
                        Assert.Equal(nulls[^1], native.IsDBNull(0));
                        Assert.Equal(native.IsDBNull(0), native.IsDBNull(1));
                        Assert.True(native.GetBoolean(2));

                        if (native.IsDBNull(0))
                        {
                            values.Add(null);
                        }
                        else
                        {
                            // WHY: The model bool normalizes 2 to true. Only the original native
                            // integral value and its actual bound replay can certify this transport.
                            Assert.Equal(2L, native.GetInt64(0));
                            var replay = native.GetValue(1);
                            Assert.IsNotType<bool>(replay);
                            values.Add(Convert.ToInt64(replay, CultureInfo.InvariantCulture));
                        }

                        Assert.False(await native.ReadAsync(cancellationToken));
                        Assert.False(await native.NextResultAsync(cancellationToken));

                        // WHY: The Act phase deliberately closes native before Assert.True(native.IsClosed); and the
                        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path
                        // owner if the Act phase throws.
                        // ReSharper disable once DisposeOnUsingVariable
                        await native.DisposeAsync();
                        Assert.True(native.IsClosed);
                    }
                }
            }

            Assert.Null(await cursor.ReadAsync(1, cancellationToken));
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedBoolTrueFalse, nulls);
        if (column is "Flag")
        {
            Assert.All(transports, Assert.Null);
            Assert.Equal(new long?[] { null, 2L }, values);
        }
        else
        {
            Assert.All(
                transports,
                failure => Assert.Equal(
                    GraphQueryFailureReason.UnsupportedCombination,
                    Assert.IsType<GraphQueryException>(failure)
                        .Reason));

            Assert.Empty(values);
        }

        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains(
                "FROM `PhysicalNulls`",
                StringComparison.Ordinal))
            .ToArray();

        var maximumReads = physical
            .Where(command => command.Sql.StartsWith(
                "SELECT `maximum`.*",
                StringComparison.Ordinal))
            .ToArray();

        var payloadReads = physical
            .Where(command => command.Sql.StartsWith(
                "SELECT `bounded`.*",
                StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(3, maximumReads.Length);
        Assert.Equal(2, payloadReads.Length);
        Assert.All(
            maximumReads,
            command =>
            {
                Assert.Contains("__doka_advance", command.Sql, StringComparison.Ordinal);
                Assert.DoesNotContain($$"""`p`.`{{column}}`""", command.Sql, StringComparison.Ordinal);
            });

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                $$"""`p`.`{{column}}`""",
                command.Sql,
                StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects NULL inspection outside the retained page's actual property and native owners.</summary>
    [Theory]
    [MemberData(nameof(Owners))]
    public async Task AcquireAsync_NativeNullObservation_RequiresActualSelectedPropertyFrameAndLivePage(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await OpenAsync(otherContext, otherExecution, otherBoundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(NullRow))!;
        var selected = metadata.FindProperty(nameof(NullRow.Flag))!;
        var absent = metadata.FindProperty(nameof(NullRow.Time))!;
        Exception? failure;
        Exception? transportFailure;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken))
        using (var cursor = range.OpenCursor([selected]))
        using (var page = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine native NULL row is absent."))
        {
            var operand = page.ReadProviderOperand(0, selected);

            if (mode == "page")
            {
                // WHY: The Act phase deliberately closes page before else if (mode == "range") and the subsequent
                // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
                // phase throws.
                // ReSharper disable once DisposeOnUsingVariable
                page.Dispose();
            }
            else if (mode == "range")
            {
                // WHY: The Act phase deliberately closes range before failure = Record.Exception(() => page.IsNull(
                // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path
                // owner if the Act phase throws.
                // ReSharper disable once DisposeOnUsingVariable
                range.Dispose();
            }

            // WHY: This synchronous rejection probe intentionally submits the expired or foreign page ownership
            // witness.
            // ReSharper disable once AccessToDisposedClosure
            failure = Record.Exception(() => page.IsNull(
                0,
                mode == "property"
                    ? absent
                    : selected,
                mode == "frame"

                    // WHY: This synchronous rejection probe intentionally submits the expired or foreign page
                    // ownership witness.
                    // ReSharper disable once AccessToDisposedClosure
                    ? otherFrame

                    // WHY: This synchronous rejection probe intentionally submits the expired or foreign page
                    // ownership witness.
                    // ReSharper disable once AccessToDisposedClosure
                    : frame));

            transportFailure = Record.Exception(() => mode == "property"

                // WHY: This synchronous rejection probe intentionally submits the expired or foreign page ownership
                // witness.
                // ReSharper disable once AccessToDisposedClosure
                ? page.ReadProviderOperand(0, absent)
                : operand.IsNull(
                    mode == "frame"

                        // WHY: This synchronous rejection probe intentionally submits the expired or foreign page
                        // ownership witness.
                        // ReSharper disable once AccessToDisposedClosure
                        ? otherFrame

                        // WHY: This synchronous rejection probe intentionally submits the expired or foreign page
                        // ownership witness.
                        // ReSharper disable once AccessToDisposedClosure
                        : frame));
        }

        await frame.CompleteAsync(cancellationToken);
        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        if (mode is "page" or "range")
        {
            Assert.IsType<ObjectDisposedException>(failure);
            Assert.IsType<ObjectDisposedException>(transportFailure);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            if (mode is "property")
            {
                Assert.Equal(
                    GraphQueryFailureReason.UnsupportedCombination,
                    Assert.IsType<GraphQueryException>(transportFailure)
                        .Reason);
            }
            else
            {
                Assert.Equal(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(transportFailure)
                        .Reason);
            }
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Empty(otherBoundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(otherHost, otherContext.Database.CurrentTransaction);
    }

    private static TheoryData<string, string> Cases(
        params string[] modes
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

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var row = model.Entity<NullRow>();
        row
            .ToTable("PhysicalNulls")
            .UseStorageEngine("InnoDB");

        row.HasKey(value => value.Id);
        row
            .Property(value => value.Id)
            .ValueGeneratedNever();

        row
            .Property(value => value.Flag)
            .HasColumnType("tinyint(1)");

        row
            .Property(value => value.Time)
            .HasColumnType("datetime(6)");
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `PhysicalNulls` (`Id`, `Flag`, `Time`)
            VALUES (1, NULL, NULL), (2, 2, '2026-10-31 12:34:56.123456')
            """,
            cancellationToken);
    }

    private static ValueTask<MySqlGraphMutationScope> OpenAsync(
        NativeContext context,
        GraphExecutionScope execution,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cancellationToken
    ) => MySqlGraphMutationScope.OpenAsync(
        context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding,
        execution,
        boundary,
        cancellationToken);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class NullRow : INativeHostEntity
    {
        public NullRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long Id { get; set; }
        public bool? Flag { get; set; }
        public DateTime? Time { get; set; }
    }
}
