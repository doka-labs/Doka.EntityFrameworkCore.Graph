namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Installs a fixed native proof integration without constructing contexts or granting permission.</summary>
internal interface IGraphHostProofRegistration
{
    /// <summary>Gets the actual EF provider identity this fixed integration supports.</summary>

    // WHY: Each registration passes its own ProviderName to the shared installer; the interface
    // keeps the provider identity part of every registration contract.
    // ReSharper disable once UnusedMemberInSuper.Global
    string ProviderName { get; }

    /// <summary>Installs preserving scoped integration without accessing a context or native state.</summary>
    void ApplyServices(
        IServiceCollection services
    );
}
