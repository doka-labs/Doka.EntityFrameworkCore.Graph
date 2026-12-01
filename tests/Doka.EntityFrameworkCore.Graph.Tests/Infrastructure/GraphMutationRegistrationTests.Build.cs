namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Fact]
    public void Build_BudgetOverlays_PreserveSelectionSharedIdentityAndDebugShape()
    {
        // Arrange
        var extension = Extension(typeof(MutationForwardingExecutor));
        var omitted = Select(extension, null);
        var foreign = Select(extension, typeof(GenericExecutor<int>));
        var debug = new Dictionary<string, string>();
        var builder = new GraphOptionsBuilder(extension);

        // Act
        var changed = builder
            .QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 19 })
            .QueryDefaults(new GraphQueryOptions { MaxRetainedSearchStates = 7 })
            .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 11 })
            .Build();

        var repeated = new GraphOptionsBuilder(changed).Build();
        changed.Info.PopulateDebugInfo(debug);

        // Assert
        Assert.Equal(typeof(MutationForwardingExecutor), changed.MutationExecutorType);
        Assert.Equal(changed.MutationExecutorType, repeated.MutationExecutorType);
        Assert.Equal(extension.ProviderPolicyType, changed.ProviderPolicyType);
        Assert.Equal(extension.QueryExecutorType, changed.QueryExecutorType);
        Assert.Equal(extension.NativeConventionType, changed.NativeConventionType);
        Assert.Equal(extension.ReferenceProviderType, changed.ReferenceProviderType);
        Assert.True(extension.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.True(changed.Info.ShouldUseSameServiceProvider(extension.Info));
        Assert.Equal(extension.Info.GetServiceProviderHashCode(), changed.Info.GetServiceProviderHashCode());
        Assert.Equal(changed.Info.GetServiceProviderHashCode(), repeated.Info.GetServiceProviderHashCode());
        Assert.False(changed.Info.ShouldUseSameServiceProvider(omitted.Info));
        Assert.False(omitted.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.False(changed.Info.ShouldUseSameServiceProvider(foreign.Info));
        Assert.Equal(typeof(MutationForwardingExecutor).FullName, debug["Doka:Graph:MutationExecutor"]);
        Assert.Equal(19, changed.QueryDefaults!.MaxExaminedTransitions);
        Assert.Equal(7, changed.QueryDefaults.MaxRetainedSearchStates);
        Assert.Equal(11, changed.QueryLimits!.MaxExaminedTransitions);
    }
}
