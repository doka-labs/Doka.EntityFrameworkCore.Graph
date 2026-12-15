namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the actual installed owner recipe when a driver warning callback throws an old error.</summary>
public sealed class GraphInstalledOwnerWarningTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphInstalledOwnerWarningTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses every selected real native server.</summary>
    public static TheoryData<string> Targets => GraphPrivateProofSharedCoordinateTests.Targets;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A post-effect driver callback cannot turn an old duplicate error into no-ownership evidence.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CreateAsync_ActualOwnerWarningWithOldDuplicateError_KeepsOwnershipUncertain(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var gate = new OwnerInsertGate();
        await using var context = database.CreateContext(interceptor: gate);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        var mode = Assert.IsType<string>(await ScalarAsync(context, "SELECT @@SESSION.sql_mode", cancellationToken));
        var comparisonMode = string.Join(
            ',',
            mode
                .Split(',')
                .Where(value => value is not "STRICT_TRANS_TABLES" and not "STRICT_ALL_TABLES"));

        var old = await PriorDuplicateAsync(context, cancellationToken);
        var parameters = new MySqlParameter("mode", comparisonMode);
        await SetModeAsync(context, parameters, cancellationToken);
        List<MySqlErrorCode> warnings = [];
        MySqlInfoMessageEventHandler callback = (_, args) =>
        {
            if (gate.Armed)
            {
                warnings.AddRange(args.Errors.Select(error => error.ErrorCode));
                throw old;
            }
        };

        connection.InfoMessage += callback;

        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var binding = context
                .Graph<WarningGraph>()
                .InGraph("abcdefghijklmnop")
                .Binding;

            var owner = binding.Descriptor.Workset.Model.FindEntityType(binding.Descriptor.Workset.OwnerEntityName)!;
            var helper = context.GetService<ISqlGenerationHelper>();
            var address = helper.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
            gate.Prefix = $$"""INSERT INTO {{address}} """;
            Assert.Equal(8, owner.FindProperty("G0")!.GetMaxLength());
            var execution = new GraphExecutionScope(
                new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
                cancellationToken);

            await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);

            // Act
            var error = await Record.ExceptionAsync(async () => await MySqlGraphInstalledWorkset<long>.CreateAsync(
                session,
                GraphInstanceKey.Of("abcdefghijklmnop"),
                cancellationToken));

            gate.Armed = false;
            var rows = await ScalarAsync(context, $$"""SELECT COUNT(*) FROM {{address}}""", cancellationToken);
            var stored = await ScalarAsync(context, $$"""SELECT `G0` FROM {{address}}""", cancellationToken);

            // Assert
            Assert.NotEmpty(warnings);
            Assert.Equal(0, gate.CompletedCallbacks);
            Assert.Equal(1L, Convert.ToInt64(rows, CultureInfo.InvariantCulture));
            Assert.Equal("abcdefgh", Assert.IsType<string>(stored));
            var failures = Assert
                .IsType<AggregateException>(error)
                .Flatten()
                .InnerExceptions;

            Assert.Contains(failures, failure => ReferenceEquals(failure, old));
            Assert.Contains(
                failures,
                failure => failure is GraphQueryException
                {
                    Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
                });

            Assert.Same(transaction, context.Database.CurrentTransaction);
            Assert.Equal(0, execution.RetainedRecords);
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            gate.Armed = false;
            connection.InfoMessage -= callback;
            await SetModeAsync(context, new MySqlParameter("mode", mode), CancellationToken.None);
        }
    }

    private static async Task<MySqlException> PriorDuplicateAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await ExecuteAsync(
            context,
            "CREATE TEMPORARY TABLE `prior_owner_duplicate` (`Id` INT NOT NULL PRIMARY KEY)",
            cancellationToken);

        try
        {
            await ExecuteAsync(context, "INSERT INTO `prior_owner_duplicate` VALUES (1)", cancellationToken);
            var error = await Assert.ThrowsAsync<MySqlException>(() => ExecuteAsync(
                context,
                "INSERT INTO `prior_owner_duplicate` VALUES (1)",
                cancellationToken));

            Assert.Equal(1062, error.Number);

            return error;
        }
        finally
        {
            await ExecuteAsync(context, "DROP TEMPORARY TABLE `prior_owner_duplicate`", CancellationToken.None);
        }
    }

    private static async Task SetModeAsync(
        NativeContext context,
        MySqlParameter parameter,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SET SESSION sql_mode=@mode";
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<WarningInstance>()
            .ToTable("WarningInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WarningInstance>()
            .Property(row => row.Id)
            .HasMaxLength(8);

        model
            .Entity<WarningNode>()
            .ToTable("WarningNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<WarningNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(8);

        model
            .Entity<WarningNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<WarningEdge>()
            .ToTable("WarningEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<WarningEdge>()
            .Property(row => row.GraphId)
            .HasMaxLength(8);

        model
            .Entity<WarningEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<WarningGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .UseInstalledWorksets("WarningWork");

            graph.Instances<WarningInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<WarningNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<WarningEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    private sealed class OwnerInsertGate : DbCommandInterceptor
    {
        internal string? Prefix { get; set; }
        internal bool Armed { get; set; }
        internal int CompletedCallbacks { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Armed = Prefix is not null && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
            {
                CompletedCallbacks++;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Defines the existing explicitly installed operation-owner contract.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WarningGraph : GraphAccess<string, long, long>;

    /// <summary>Declares a finite graph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WarningInstance
    {
        /// <summary>Gets or sets the graph identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Declares an ordinary scoped node.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WarningNode
    {
        /// <summary>Gets or sets its graph identity.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Declares an ordinary scoped multigraph edge.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WarningEdge
    {
        /// <summary>Gets or sets its graph identity.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets its edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its first endpoint.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its second endpoint.</summary>
        public long To { get; set; }
    }
}
