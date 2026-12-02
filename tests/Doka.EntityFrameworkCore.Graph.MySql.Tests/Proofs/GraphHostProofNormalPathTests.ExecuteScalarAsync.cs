namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [MemberData(nameof(Selections))]
    public async Task ExecuteScalarAsync_OriginalHostOrderScalarSuppressionAndResultReplacements_SurviveForwarding(
        string target,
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

        List<string> events = [];
        var first = new ResultHost("first", events, 5, 7);
        var second = new ResultHost("second", events, 6, 8);
        await using var context = CreateContext(database, true, host: first, secondHost: second);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var authority = MySqlGraphSessionLease.PeekAuthority(connection.DbConnection);
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();
        var original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(
            ((IInfrastructure<IServiceProvider>)context).Instance);

        var command = context
            .GetService<IRawSqlCommandBuilder>()
            .Build("SELECT dg_missing_suppressed_command");

        var arguments = new RelationalCommandParameterObject(
            connection,
            null,
            null,
            context,
            logger,
            CommandSource.ExecuteSqlRaw);

        // Act
        var result = asynchronous
            ? await command.ExecuteScalarAsync(arguments, cancellationToken)

            // WHY: The theory independently qualifies synchronous scalar dispatch and authority observation.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : command.ExecuteScalar(arguments);

        var stillActive = authority?.IsRetired is false;
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(8L, Assert.IsType<long>(result));
        Assert.Equal(s_expectedStringFirstExecutingSecondExecutingFirstExecutedSecondExecuted, events);
        Assert.Equal(new object?[] { "unsuppressed", 6L }, first.Inputs);
        Assert.Equal(new object?[] { 5L, 7L }, second.Inputs);
        Assert.True(
            Assert.IsType<MySqlGraphHostProofAuthority>(authority)
                .ObservedEfBirth);

        Assert.True(stillActive);
        Assert.Same(original.Interceptors, logger.Interceptors);
        Assert.Same(
            original.Interceptors?.Aggregate<IDbCommandInterceptor>(),
            context
                .GetService<IInterceptors>()
                .Aggregate<IDbCommandInterceptor>());

        var callbackCancellationToken = asynchronous
            ? cancellationToken
            : CancellationToken.None;

        Assert.Equal(new[] { callbackCancellationToken, callbackCancellationToken }, first.Tokens);
        Assert.Equal(new[] { callbackCancellationToken, callbackCancellationToken }, second.Tokens);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
