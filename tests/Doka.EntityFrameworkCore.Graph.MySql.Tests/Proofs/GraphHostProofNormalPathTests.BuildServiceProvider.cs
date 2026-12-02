namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildServiceProvider_CustomOriginalTypeOrFactory_StaysLazyScopedAndDisposedOnce(
        bool factory
    )
    {
        // Arrange
        var construction = new ConstructionProbe();
        List<Type> requests = [];
        IServiceCollection registrations = new ServiceCollection();
        registrations.AddSingleton(construction);

        if (factory)
        {
            registrations.AddScoped<IRelationalCommandDiagnosticsLogger>(provider =>
                new ProbeOriginal(provider.GetRequiredService<ConstructionProbe>()));
        }
        else
        {
            registrations.AddScoped<IRelationalCommandDiagnosticsLogger, ProbeOriginal>();
        }

        Type[] forbidden = [typeof(ICurrentDbContext), typeof(IModel), typeof(IRelationalConnection)];

        foreach (var type in forbidden)
        {
            registrations.Add(
                ServiceDescriptor.Scoped(
                    type,
                    _ =>
                    {
                        requests.Add(type);

                        throw new InvalidOperationException("Construction requested " + type.Name);
                    }));
        }

        var registration = new MySqlGraphHostProofRegistration();
        registration.ApplyServices(registrations);
        registration.ApplyServices(registrations);
        ProbeOriginal? original;
        bool returned;
        int before;

        // Act
        using (var provider = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            using var scope = provider.CreateScope();
            var wrapper = scope.ServiceProvider.GetRequiredService<IRelationalCommandDiagnosticsLogger>();
            before = construction.Constructors;
            returned = wrapper.ShouldLogCommandExecute(DateTimeOffset.UtcNow);
            original = GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(
                    scope.ServiceProvider)
                as ProbeOriginal;
        }

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(1, construction.Constructors);
        Assert.Equal(1, construction.Disposals);
        Assert.False(returned);
        Assert.Equal(
            1,
            Assert.IsType<ProbeOriginal>(original)
                .ExecuteChecks);

        Assert.Empty(requests);
    }
}
