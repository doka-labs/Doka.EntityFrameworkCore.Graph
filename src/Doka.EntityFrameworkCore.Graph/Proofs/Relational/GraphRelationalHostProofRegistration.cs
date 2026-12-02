namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Installs the shared Host-save pipeline after the native provider has registered services.</summary>
internal static class GraphRelationalHostProofRegistration
{
    /// <summary>Preserves the original scoped EF services before installing the native proof observer.</summary>
    internal static void Install(
        IServiceCollection services,
        Type registrationType,
        string providerName,
        Assembly providerAssembly,
        GraphRelationalHostProofPlatform platform
    )
    {
        GraphRelationalPagingServices.Install(services, providerAssembly);
        GraphHostProofServiceRegistration.WrapServices(services, registrationType, providerName);
        GraphHostProofServiceRegistration.WrapCommandDiagnostics(
            services,
            provider => new GraphRelationalHostCommandDiagnostics(provider, platform));

        services.TryAdd(
            ServiceDescriptor.Scoped<GraphHostSaveCoordinator>(provider =>
                new GraphRelationalHostSaveCoordinator(provider, platform.ReadPlatform)));
    }
}
