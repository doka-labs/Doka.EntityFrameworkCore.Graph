namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Fact]
    public async Task InspectSupport_AServiceWithoutAnExplicitSelection_RemainsMissingForInquiryAndExecution()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        var extension = Select(builder.Options.FindExtension<GraphOptionsExtension>()!, null);
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(extension);
        IServiceCollection services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        services.AddScoped<GraphMutationExecutor, MutationForwardingExecutor>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var guard = new OfflineConnectionGuard();
        builder
            .UseInternalServiceProvider(provider)
            .AddInterceptors(guard);

        await using var context = new MappingContext(builder.Options)
        {
            Configuration = MappingDefinitions.ConfigureBasic,
        };

        var writer = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);
        var error = await Record.ExceptionAsync(() => writer
            .Edge(1, 2)
            .RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            "MutationExecutorRequired",
            Assert.Single(support.Requirements)
                .Code);

        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, guard.OpenAttempts);
    }
}
