namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("foreign")]
    public void Add_FinalResolvedPreparerTopology_IsCheckedBeforeSelectedSaveSql(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(
            alterServices: services =>
            {
                if (kind is "missing" or "foreign")
                {
                    for (var index = services.Count - 1; index >= 0; index--)
                    {
                        if (!services[index].IsKeyedService
                            && services[index].ServiceType == typeof(ICommandBatchPreparer))
                        {
                            services.RemoveAt(index);
                        }
                    }
                }

                if (kind is "additional" or "foreign")
                {
                    services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
                }
            });

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            fixture.Context.Add(
                new BasicNode
                {
                    GraphId = Guid.Empty,
                    Id = 11,
                });

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            fixture.Context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        if (kind is "missing")
        {
            Assert.Contains(nameof(ICommandBatchPreparer), rejected.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
            Assert.Equal(0, fixture.Executor.Calls);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Add_LateServiceReplacement_CannotBypassTheOrdinarySelectedSaveGuard(
        bool executor,
        bool specificOriginal,
        bool beforeGraph
    )
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        var guard = new OfflineConnectionGuard();
        var contract = executor
            ? typeof(IBatchExecutor)
            : typeof(ICommandBatchPreparer);

        var replacement = executor
            ? typeof(HostProofTestExecutor)
            : typeof(HostProofTestPreparer);

        IServiceCollection native = new ServiceCollection();
        native.AddEntityFrameworkDokaMySql();
        var original = native.Single(item => !item.IsKeyedService && item.ServiceType == contract)
                .ImplementationType
            ?? throw new InvalidOperationException("The native original has no concrete type.");

        if (beforeGraph)
        {
            Replace();
        }

        HostProofTestFixture.NativeOptions(builder);

        if (!beforeGraph)
        {
            Replace();
        }

        builder.AddInterceptors(guard);
        using var context = new MappingContext(builder.Options)
        {
            Configuration = model => HostProofTestFixture.Configure(model, true, false),
        };

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Add(
                new BasicNode
                {
                    GraphId = Guid.Empty,
                    Id = 11,
                });

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.SaveChanges();
        });

        // Assert
        var rejected = Assert.IsType<InvalidOperationException>(error);

        Assert.Contains("selected Host-proof integration", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, guard.OpenAttempts);

        void Replace()
        {
            var core = builder.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                core.WithReplacedService(
                    contract,
                    replacement,
                    specificOriginal
                        ? original
                        : null));
        }
    }
}
