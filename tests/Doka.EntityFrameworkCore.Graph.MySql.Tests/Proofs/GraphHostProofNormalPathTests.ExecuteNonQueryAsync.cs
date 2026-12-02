namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [MemberData(nameof(Selections))]
    public async Task
        ExecuteNonQueryAsync_ExplicitHostNullAggregate_ObservesActualForeignConnectionFaultsWithoutAModelArgument(
            string target,
            bool canceled
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var empty = CreateContext(database, false, noHostCommands: true);
        await using var owner = CreateContext(database, true);
        var logger = empty.GetService<IRelationalCommandDiagnosticsLogger>();
        await empty.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
        var warmedAt = DateTimeOffset.UtcNow;
        var aggregate = empty
            .GetService<IInterceptors>()
            .Aggregate<IDbCommandInterceptor>();

        var originalSuppressed = !logger.ShouldLogCommandExecute(warmedAt);
        await using var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
        var connection = owner.GetService<IRelationalConnection>();
        var native = connection.DbConnection;
        var authority = MySqlGraphSessionLease.PeekAuthority(native);
        var command = owner
            .GetService<IRawSqlCommandBuilder>()
            .Build(
                canceled
                    ? "DO 1"
                    : "SELECT dg_missing_normal_path_column");

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (canceled)
        {
            await operation.CancelAsync();
        }

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            null,
            logger,
            CommandSource.ExecuteSqlRaw);

        // Act
        var error = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(arguments, operation.Token));
        var retired = authority?.IsRetired;
        var stillOwned = ReferenceEquals(connection.CurrentTransaction, transaction);
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(aggregate);
        Assert.True(originalSuppressed);
        Assert.NotSame(native, empty.Database.GetDbConnection());
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(retired);
        Assert.True(stillOwned);

        if (canceled)
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.IsType<MySqlException>(error);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(FaultCallbacks))]
    public async Task ExecuteNonQueryAsync_NativeEpochFault_IsObservedBeforeAThrowingHostCallback(
        string target,
        bool canceled,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var expected = new InvalidOperationException("The Host fault callback failed.");
        var observer = new ThrowingFaultHost(expected);
        await using var context = CreateContext(database, true, host: observer);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        observer.Authority = authority;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (canceled)
        {
            await operation.CancelAsync();

            if (!asynchronous)
            {
                // WHY: Synchronous EF commands have no operation-token argument. This Host
                // callback supplies a real cancellation to EF's public command catch path.
                observer.SynchronousCancellation = operation.Token;
            }
        }

        var command = context
            .GetService<IRawSqlCommandBuilder>()
            .Build(
                canceled
                    ? "DO 1"
                    : "SELECT dg_missing_normal_path_column");

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            context,
            context.GetService<IRelationalCommandDiagnosticsLogger>(),
            CommandSource.ExecuteSqlRaw);

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(arguments, operation.Token))
            : Record.Exception(() => command.ExecuteNonQuery(arguments));

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(expected, error);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(observer.SawRetired);
        Assert.Equal(1, observer.Callbacks);

        if (!canceled)
        {
            Assert.IsType<MySqlException>(observer.NativeFailure);
        }

        if (asynchronous)
        {
            Assert.Equal(operation.Token, observer.CallbackToken);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteNonQueryAsync_ExternalSharedProvider_KeepsScopedOriginalsAndObservesAForeignEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var options = new DbContextOptionsBuilder<NativeContext>();
        options.UseMySql(
            ConnectionString(database),
            database.Target.NativeVersion,
            native => native.UseGraphs());

        IServiceCollection registrations = new ServiceCollection();
        registrations.AddSingleton<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();
        ((IDbContextOptionsExtension)options.Options.FindExtension<GraphOptionsExtension>()!)
            .ApplyServices(registrations);

        await using var provider = registrations.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });

        options.UseInternalServiceProvider(provider);
        await using var empty = new NativeContext(options.Options)
        {
            Configuration = NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = database.Target.ServerVersion,
        };

        await using var owner = new NativeContext(options.Options)
        {
            Configuration = ConfigureSelected,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(empty);
        database.TrackContext(owner);
        var emptyLogger = empty.GetService<IRelationalCommandDiagnosticsLogger>();
        var ownerLogger = owner.GetService<IRelationalCommandDiagnosticsLogger>();
        await using var transaction = await owner.Database.BeginTransactionAsync(cancellationToken);
        var connection = owner.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        var command = owner
            .GetService<IRawSqlCommandBuilder>()
            .Build("SELECT dg_missing_normal_path_column");

        // Act
        var error = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(
            new RelationalCommandParameterObject(
                connection,
                null,
                null,
                null,
                emptyLogger,
                CommandSource.ExecuteSqlRaw),
            cancellationToken));

        var retired = authority?.IsRetired;
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        var emptyWrapper = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(emptyLogger);
        var ownerWrapper = Assert.IsType<MySqlGraphHostProofCommandDiagnostics>(ownerLogger);

        Assert.NotSame(emptyWrapper, ownerWrapper);
        Assert.NotSame(emptyWrapper.Original, ownerWrapper.Original);
        Assert.True(
            GraphModelMapping.GetHostProofIndex(empty.Model)
                .IsEmpty);

        Assert.False(
            GraphModelMapping.GetHostProofIndex(owner.Model)
                .IsEmpty);

        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(retired);
        Assert.IsType<MySqlException>(error);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
