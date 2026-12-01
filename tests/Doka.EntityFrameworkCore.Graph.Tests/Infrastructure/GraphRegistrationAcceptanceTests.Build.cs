namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void Build_HostBudgetOverlay_PreservesNativeConventionAndServiceShape()
    {
        // Arrange
        var extension = NativeExtension();
        var builder = new GraphOptionsBuilder(extension);

        // Act
        var changed = builder
            .QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 80 })
            .QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 20 })
            .Build();

        // Assert
        Assert.NotNull(extension.NativeConventionType);
        Assert.Equal(extension.NativeConventionType, changed.NativeConventionType);
        Assert.Equal(extension.QueryExecutorType, changed.QueryExecutorType);
        Assert.Equal(extension.ReferenceProviderType, changed.ReferenceProviderType);
        Assert.True(extension.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.Equal(extension.Info.GetServiceProviderHashCode(), changed.Info.GetServiceProviderHashCode());
        Assert.Equal(80, changed.QueryDefaults!.MaxExaminedTransitions);
        Assert.Equal(20, changed.QueryLimits!.MaxRetainedSearchStates);
    }
}
