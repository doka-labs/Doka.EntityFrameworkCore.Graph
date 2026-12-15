namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves native result rows and command provenance when one column reuses its typed input.</summary>
public sealed class GraphSetUniformBatchTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphSetUniformBatchTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks both storage modes with ordinary, altered-input and forged-completion callbacks.</summary>
    public static TheoryData<string, bool, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    foreach (var schedule in new[] { "success", "mutate", "forge", "shape" })
                    {
                        cases.Add(target.Alias, installed, schedule);
                    }
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Sharing an identical origin never merges duplicate rows or weakens native input/count checks.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AppendAsync_UniformOrigin_PreservesVariedKeysDuplicatesAndNativeCommandGuards(
        string target,
        bool installed,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("Uniform"));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fault = new BatchFault(schedule);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(
            GraphBinding.Create(context, typeof(NativeDirectedGraph)),
            execution,
            true,
            cancellationToken);

        await using var tables = new MySqlGraphSetTable(session, GraphInstanceKey.Of(7L));
        var address = await tables.CreateAsync(cancellationToken);
        fault.Address = address;
        object?[][] input = schedule is "shape"
            ? [[101L]]
            : [[101L, 201L, 1], [101L, 202L, 0], [101L, 201L, 1]];

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await tables.AppendAsync(address, ["O0", "K0", "Direct"], input, cancellationToken));

        fault.Armed = false;
        var rows = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""
            SELECT `Sequence`,`O0`,`K0`,`Direct`,`Kind`,`EffectOperation`,`EffectKind`
            FROM ({{tables.RelationSql(address)}}) AS `stored`
            ORDER BY `Sequence`
            """,
            tables.ReadParameters(address, cancellationToken),
            cancellationToken);

        // WHY: Release set tables and their borrowed session before checking uniform-origin failure/row results and
        // the closed resource ledger.
        // ReSharper disable once DisposeOnUsingVariable
        await tables.DisposeAsync();

        // WHY: The borrowed session is released before the batch results and the closed resource ledger are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        if (schedule is "mutate")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Equal(1, fault.ExecutingCalls);
            Assert.Null(fault.NativeCount);
            Assert.Empty(rows);
        }
        else if (schedule is "shape")
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Equal(0, fault.ExecutingCalls);
            Assert.Null(fault.NativeCount);
            Assert.Empty(rows);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1, fault.ExecutingCalls);
            Assert.Equal(3, fault.NativeCount);
            Assert.Equal(1, fault.UniformOriginInputs);
            Assert.Equal(2, fault.RepeatedVariedKeyInputs);
            Assert.Equal(new long[] { 1, 2, 3 }, rows.Select(row => Number(row, "Sequence")));
            Assert.Equal(new long[] { 101, 101, 101 }, rows.Select(row => Number(row, "O0")));
            Assert.Equal(new long[] { 201, 202, 201 }, rows.Select(row => Number(row, "K0")));
            Assert.Equal(new long[] { 1, 0, 1 }, rows.Select(row => Number(row, "Direct")));
            Assert.All(
                rows,
                row =>
                {
                    Assert.Equal(0, Number(row, "Kind"));
                    Assert.Equal(0, Number(row, "EffectOperation"));
                    Assert.Equal(0, Number(row, "EffectKind"));
                });
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static long Number(
        Dictionary<string, object?> row,
        string column
    ) => Convert.ToInt64(row[column], CultureInfo.InvariantCulture);

    private sealed class BatchFault : DbCommandInterceptor
    {
        private readonly string _schedule;

        public BatchFault(
            string schedule
        )
        {
            _schedule = schedule;
        }

        internal string? Address { get; set; }
        internal bool Armed { get; set; } = true;
        internal int ExecutingCalls { get; private set; }
        internal int UniformOriginInputs { get; private set; }
        internal int RepeatedVariedKeyInputs { get; private set; }
        internal int? NativeCount { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                ExecutingCalls++;
                var parameters = command
                    .Parameters
                    .Cast<DbParameter>()
                    .ToArray();

                UniformOriginInputs = parameters.Count(parameter => parameter.Value is 101L);
                RepeatedVariedKeyInputs = parameters.Count(parameter => parameter.Value is 201L);

                if (_schedule is "mutate")
                {
                    Assert.Single(parameters, parameter => parameter.Value is 101L)
                        .Value = 999L;
                }
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                NativeCount = result;

                return ValueTask.FromResult(
                    _schedule is "forge"
                        ? 991
                        : result);
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && Address is { } address
            && GraphStatementText
                .WithoutSortSetting(command.CommandText)
                .StartsWith($$"""INSERT INTO {{address}} """, StringComparison.Ordinal);
    }
}
