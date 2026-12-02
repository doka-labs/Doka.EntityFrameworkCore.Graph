namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [MemberData(nameof(Selections))]
    public async Task Aggregate_ActualModelSelection_PreservesCommandAggregationAndOriginalLoggerSuppression(
        string target,
        bool selected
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

        await using var context = CreateContext(database, selected);
        var services = ((IInfrastructure<IServiceProvider>)context).Instance;
        var original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(services);
        var wrapper = context.GetService<IInterceptors>();
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();
        var observedAt = DateTimeOffset.UtcNow;

        // Act
        var host = original.Interceptors?.Aggregate<IDbCommandInterceptor>();
        var commands = wrapper.Aggregate<IDbCommandInterceptor>();
        var result = await context.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
        var createEnabled = logger.ShouldLogCommandCreate(observedAt);
        var executeEnabled = logger.ShouldLogCommandExecute(observedAt);

        // Assert
        Assert.Same(host, commands);
        Assert.Equal(
            selected,
            !GraphModelMapping.GetHostProofIndex(context.Model)
                .IsEmpty);

        Assert.Same(wrapper, original.Interceptors);
        Assert.Same(original.Interceptors, logger.Interceptors);
        Assert.Equal(original.ShouldLogCommandCreate(observedAt), createEnabled);
        Assert.Equal(original.ShouldLogCommandExecute(observedAt), executeEnabled);
        Assert.Equal(0, result);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Aggregate_ModelConstruction_CanExecuteARealModelLessCommandWithoutInterceptorReentry(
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

        var options = new DbContextOptionsBuilder<ModelRouteContext>();
        options.UseMySql(
            ConnectionString(database),
            database.Target.NativeVersion,
            provider => provider.UseGraphs());

        await using var context = new ModelRouteContext(options.Options);
        database.TrackContext(context);

        // Act
        var model = context.Model;
        var aggregate = context
            .GetService<IInterceptors>()
            .Aggregate<IDbCommandInterceptor>();

        // Assert
        Assert.Equal(1, context.ModelCommands);
        Assert.Equal(0, context.CommandResult);
        Assert.False(
            GraphModelMapping.GetHostProofIndex(model)
                .IsEmpty);

        Assert.Same(
            context
                .GetService<IRelationalCommandDiagnosticsLogger>()
                .Interceptors
                ?.Aggregate<IDbCommandInterceptor>(),
            aggregate);

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
