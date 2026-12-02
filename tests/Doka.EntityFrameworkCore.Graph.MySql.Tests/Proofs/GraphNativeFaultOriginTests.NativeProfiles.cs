namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    /// <summary>Gets actual Graph/EF scalar producers and the default/explicit no-event logger profiles.</summary>
    public static TheoryData<string, bool, bool> NativeProfiles
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, false);
                cases.Add(targets[index].Alias, false, true);
                cases.Add(targets[index].Alias, true, false);
                cases.Add(targets[index].Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Gets independent creation, synchronous, asynchronous and suspended callback failures.</summary>
    public static TheoryData<string, string> CallbackProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();
            string[] profiles =
            [
                "creating", "created", "initialized", "sync-executing", "sync-executed",
                "async-executing", "async-executed", "pending-executing", "pending-executed",
            ];

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var profile in profiles)
                {
                    cases.Add(targets[index].Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets a driver callback with an active Host or a real tracked rollback that changes its epoch.</summary>
    public static TheoryData<string, bool> DriverProfiles
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets actual creation and synchronous/asynchronous execution redirection callbacks.</summary>
    public static TheoryData<string, string> RedirectionProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "initialized");
                cases.Add(targets[index].Alias, "sync-executing");
                cases.Add(targets[index].Alias, "async-executing");
            }

            return cases;
        }
    }

    private static async Task ProtectAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    )
    {
        var context = scope.Lease.Context;
        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The native instance table is not mapped.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native identity is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        // WHY: Opening captures only the Host frame. Fault probes need a genuine closed InnoDB
        // protection reader and its qualified marker before callbacks or effects can be exercised.
        var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            scope,
            table,
            null,
            new Dictionary<IProperty, object?> { [key] = 7L },
            "PRIMARY",
            MySqlGraphWriterLock.Update,
            cancellationToken);

        await using (read)
        {
            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                scope.Execution.AcquireTransition();
            }
        }

        await read.CompleteAsync(cancellationToken);
    }

    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await ExecuteAsync(context, "INSERT INTO `OriginRows` (`Id`,`Value`) VALUES (1,1)", cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginOld` (`Id`,`Value`) VALUES (1,1)", cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginDuplicates` (`Id`,`Value`) VALUES (1,1)", cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        Map<OriginRow>("OriginRows");
        Map<OldRow>("OriginOld");
        Map<DuplicateRow>("OriginDuplicates");
        Map<SentinelRow>("OriginSentinel");

        void Map<TRow>(
            string table
        )
            where TRow : class
        {
            var entity = model.Entity<TRow>();
            entity.ToTable(table);
            entity.HasKey("Id");
            entity
                .Property<long>("Id")
                .ValueGeneratedNever();
        }
    }

    private static NativeContext CreateContext(
        NativeDatabase database,
        bool noEvents
    )
    {
        if (!noEvents)
        {
            return database.CreateContext();
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Scoped<IInterceptors, NativeNullInterceptors>()),
            observeSingletons: false);

        var core = options.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
            core.WithLoggingCacheTime(TimeSpan.FromDays(1)));

        var context = new NativeContext(options.Options)
        {
            Configuration = Configure,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static async Task OpenSnapshotAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, true, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
    }

    private static async Task<MySqlException> OldAbortAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await OpenSnapshotAsync(context, cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await ScalarAsync(context, "SELECT `Value` FROM `OriginOld` WHERE `Id` = 1", cancellationToken);
        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `OriginOld` SET `Value` = `Value` + 1 WHERE `Id` = 1",
            cancellationToken);

        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () => await ScalarAsync(
                context,
                "SELECT `Value` FROM `OriginOld` WHERE `Id` = 1 FOR UPDATE",
                cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                writer,
                (sql, callbackCancellationToken) => ExecuteAsync(context, sql, callbackCancellationToken),
                cancellationToken);

        return failure is MySqlException abort
            && abort.Number
            == (database.Target.IsMariaDb
                ? 1020
                : 1213)
                ? abort
                : throw new InvalidOperationException(
                    "The old-error fixture did not produce the actual native abort.",
                    failure);
    }

    private static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    ) => _ = await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync(cancellationToken);

            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task<int> ExecuteTargetAsync(
        MySqlGraphMutationScope scope,
        GraphExecutionScope execution,
        bool asynchronous,
        CancellationToken cancellationToken,
        string sql = TargetSql
    )
    {
        if (asynchronous)
        {
            return await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, sql, null, cancellationToken);
        }

        var (command, values) = MySqlGraphCommand.Create(scope.Lease, sql);
        using var producer = scope.Lease.BeginCommandExecution();

        // WHY: The sync profile must qualify synchronous command dispatch independently of the async route.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        return command.ExecuteNonQuery(values);
    }

    private static IRelationalCommandDiagnosticsLogger Original(
        NativeContext context
    )
    {
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();

        return logger is MySqlGraphHostProofCommandDiagnostics preserving
            ? preserving.Original
            : logger;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OriginRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OldRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DuplicateRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SentinelRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    private class DecisionsOriginal : MySqlGraphCommandDiagnosticsForwarder
    {
        public DecisionsOriginal(
            IRelationalCommandDiagnosticsLogger inner
        )
        {
            Inner = inner;
        }

        internal bool LogExecution { get; set; } = true;
        protected override IRelationalCommandDiagnosticsLogger Inner { get; }

        public override bool ShouldLogCommandCreate(
            DateTimeOffset now
        ) => false;

        public override bool ShouldLogCommandExecute(
            DateTimeOffset now
        ) => LogExecution;
    }

    private sealed class ErrorReplacement : DbCommandInterceptor
    {
        internal Exception Replacement { get; } =
            new InvalidOperationException("The Host replaced its Error callback.");

        internal Exception? NativeFailure { get; private set; }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == DuplicateSql)
            {
                NativeFailure = eventData.Exception;

                throw Replacement;
            }

            return Task.CompletedTask;
        }
    }
}
