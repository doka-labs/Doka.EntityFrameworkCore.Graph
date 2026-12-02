namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Keeps the Host's own transaction logging configuration behind Graph's marker diagnostics.</summary>
public sealed partial class GraphNativeMarkerDiagnosticsTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeMarkerDiagnosticsTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Sensitive logging and a Host transaction interceptor reach Host code through the replacement.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task TransactionLogger_HostLoggingConfiguration_IsTheHostsOriginalConfiguration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var interceptor = new HostTransactionInterceptor();
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = CreateContext(database, sensitive: true, interceptor);
        var original = GraphHostProofServiceRegistration
            .Original<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>(context.GetInfrastructure());

        // Act
        var logger = context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>();
        await using (await context.Database.BeginTransactionAsync(cancellationToken)) { }

        // Assert
        Assert.IsType<MySqlGraphNativeMarkerDiagnostics>(logger);
        Assert.NotSame(original, logger);
        Assert.Same(original.Logger, logger.Logger);
        Assert.Same(original.DiagnosticSource, logger.DiagnosticSource);
        Assert.Same(original.DbContextLogger, logger.DbContextLogger);
        Assert.Same(original.Interceptors, logger.Interceptors);
        Assert.True(logger.ShouldLogSensitiveData());
        Assert.Equal(1, interceptor.Started);
    }

    /// <summary>Without Host logging options the replacement reports no sensitive data logging.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task TransactionLogger_NoHostLoggingConfiguration_ReportsNoSensitiveDataLogging(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = CreateContext(database, sensitive: false, interceptor: null);

        // Act
        var logger = context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>();

        // Assert
        Assert.IsType<MySqlGraphNativeMarkerDiagnostics>(logger);
        Assert.False(logger.ShouldLogSensitiveData());
    }

    private Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(
        target,
        configure: null,
        hostFilters: false,
        accessRuleFilter: false,
        cancellationToken: cancellationToken);

    private static NativeContext CreateContext(
        NativeDatabase database,
        bool sensitive,
        IInterceptor? interceptor
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, pooling: false, reset: true);

        if (sensitive)
        {
            options.EnableSensitiveDataLogging();
        }

        if (interceptor is not null)
        {
            options.AddInterceptors(interceptor);
        }

        return new NativeContext(options.Options);
    }
}
