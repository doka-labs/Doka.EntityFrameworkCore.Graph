namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void UseMySql_NativeRegistration_ReturnsTheBuilderAndParameterlessCallsPreserveOptions()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        MySqlDbContextOptionsBuilder? native = null;
        MySqlDbContextOptionsBuilder? registered = null;

        // Act
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
            provider =>
            {
                native = provider;
                registered = provider.UseGraphs(graph => graph
                    .QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 200 })
                    .QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 50 }));

                provider.UseGraphs();
                provider.UseGraphs();
            });

        var extension = builder.Options.FindExtension<GraphOptionsExtension>();

        // Assert
        Assert.Same(native, registered);
        Assert.NotNull(extension);
        Assert.Equal(200, extension.QueryDefaults!.MaxExaminedTransitions);
        Assert.Equal(50, extension.QueryLimits!.MaxRetainedSearchStates);
        Assert.Single(builder.Options.Extensions.OfType<GraphOptionsExtension>());
    }

    [Fact]
    public void UseMySql_CallbackOverlaysOnlyNonnullDimensionsAndFailure_KeepsTheTargetUnchanged()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        GraphOptionsExtension? beforeFailure = null;
        Exception? callbackFailure = null;

        // Act
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
            provider =>
            {
                provider.UseGraphs(graph => graph
                    .QueryDefaults(
                        new GraphQueryOptions
                        {
                            MaxElapsedTime = TimeSpan.FromSeconds(3),
                            MaxExaminedTransitions = 100,
                        })
                    .QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 40 }));

                provider.UseGraphs(graph => graph.QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxElapsedTime = null,
                        MaxExaminedTransitions = 75,
                    }));

                beforeFailure = builder.Options.FindExtension<GraphOptionsExtension>();
                callbackFailure = Record.Exception(() => provider.UseGraphs(graph =>
                {
                    graph.QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 1 });
                    graph.QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 1 });
                    throw new CallbackFailure();
                }));
            });

        var afterFailure = builder.Options.FindExtension<GraphOptionsExtension>();

        // Assert
        Assert.IsType<CallbackFailure>(callbackFailure);
        Assert.Same(beforeFailure, afterFailure);
        Assert.Equal(TimeSpan.FromSeconds(3), afterFailure!.QueryDefaults!.MaxElapsedTime);
        Assert.Equal(75, afterFailure.QueryDefaults.MaxExaminedTransitions);
        Assert.Equal(40, afterFailure.QueryLimits!.MaxRetainedSearchStates);
    }

    [Fact]
    public void UseMySql_NegativeBudget_IsRejectedBeforeRegistrationIsPublished()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();

        // Act
        var capturedError = Record.Exception(() => builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
            provider => provider.UseGraphs(graph =>
                graph.QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = -1 }))));

        // Assert
        var error = Assert.IsType<ArgumentOutOfRangeException>(capturedError);

        Assert.NotNull(error);
        Assert.Null(builder.Options.FindExtension<GraphOptionsExtension>());
    }
}
