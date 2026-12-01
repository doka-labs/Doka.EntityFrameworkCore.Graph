namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void ConfigureAdmission_Registration_IsIdempotentAndPreservesHostInterceptorsAndOverlayIdentity()
    {
        // Arrange
        var builder = HostProofTestFixture.NativeOptions();
        var before = builder.Options.FindExtension<GraphOptionsExtension>()!;
        var host = new HostInterceptor();
        builder.AddInterceptors(host);
        var changed = new GraphOptionsBuilder(before)
            .QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 13 })
            .Build();

        // Act
        GraphHostProofServiceRegistration.ConfigureAdmission(builder);
        GraphHostProofServiceRegistration.ConfigureAdmission(builder);
        var interceptors = builder.Options.FindExtension<CoreOptionsExtension>()!.Interceptors!.ToArray();

        // Assert
        Assert.Equal(before.HostProofRegistrationType, changed.HostProofRegistrationType);
        Assert.True(before.Info.ShouldUseSameServiceProvider(changed.Info));
        Assert.Equal(before.Info.GetServiceProviderHashCode(), changed.Info.GetServiceProviderHashCode());
        Assert.Single(interceptors, value => ReferenceEquals(value, host));
        Assert.Single(interceptors, value => value is GraphHostProofSaveAdmissionInterceptor);
    }
}
