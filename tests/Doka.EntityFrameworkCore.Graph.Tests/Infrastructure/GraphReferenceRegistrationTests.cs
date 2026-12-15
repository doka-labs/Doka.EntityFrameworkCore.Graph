namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphReferenceRegistrationTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(GraphReferenceProvider))]
    [InlineData(typeof(IGraphProviderModelPolicy))]
    public void Constructor_ReferenceProviderSelection_RequiresAConcreteNativeService(
        Type type
    )
    {
        // Arrange
        var extension = NativeExtension();

        // Act
        var error = Assert.Throws<ArgumentException>(() => new GraphOptionsExtension(
            extension.ProviderPolicyType,
            referenceProviderType: type));

        // Assert
        Assert.Equal("referenceProviderType", error.ParamName);
    }

    [Fact]
    public void ApplyServices_NativeRegistration_PublishesOneSingletonWithoutSharingContextRoutes()
    {
        // Arrange
        var extension = NativeExtension();
        IServiceCollection services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        var guard = new OfflineConnectionGuard();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var firstService = first.ServiceProvider.GetRequiredService<GraphReferenceProvider>();
        var secondService = second.ServiceProvider.GetRequiredService<GraphReferenceProvider>();
        using var firstContext = ReferenceContext(provider, guard, "OfflineFirst");
        using var secondContext = ReferenceContext(provider, guard, "OfflineSecond");
        var firstAddress = firstService.CaptureAddress(firstContext);
        var secondAddress = secondService.CaptureAddress(secondContext);
        var repeatedAddress = firstService.CaptureAddress(firstContext);

        // Assert
        var descriptor = Assert.Single(services, service => service.ServiceType == typeof(GraphReferenceProvider));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.Equal(extension.ReferenceProviderType, descriptor.ImplementationType);
        Assert.Same(firstService, secondService);
        Assert.Equal(firstAddress, repeatedAddress);
        Assert.NotEqual(firstAddress, secondAddress);
        Assert.Equal("OfflineFirst", firstAddress.Database);
        Assert.Equal("OfflineSecond", secondAddress.Database);
        Assert.Equal(0, guard.OpenAttempts);
    }

    [Theory]
    [InlineData("scoped")]
    [InlineData("transient")]
    [InlineData("foreign")]
    [InlineData("factory")]
    [InlineData("instance")]
    [InlineData("duplicate")]
    public void ApplyServices_ConflictingReferenceDescriptors_AreRejectedBeforeTryAdd(
        string kind
    )
    {
        // Arrange
        var extension = NativeExtension();
        var type = extension.ReferenceProviderType!;
        IServiceCollection services = new ServiceCollection();
        var descriptor = kind switch
        {
            "scoped" => ServiceDescriptor.Scoped(typeof(GraphReferenceProvider), type),
            "transient" => ServiceDescriptor.Transient(typeof(GraphReferenceProvider), type),
            "foreign" => ServiceDescriptor.Singleton(typeof(GraphReferenceProvider), typeof(string)),
            "factory" => ServiceDescriptor.Singleton(
                typeof(GraphReferenceProvider),
                _ => Activator.CreateInstance(type)!),
            "instance" => ServiceDescriptor.Singleton(typeof(GraphReferenceProvider), Activator.CreateInstance(type)!),
            _ => ServiceDescriptor.Singleton(typeof(GraphReferenceProvider), type),
        };

        services.Add(descriptor);

        if (kind is "duplicate")
        {
            services.Add(ServiceDescriptor.Singleton(typeof(GraphReferenceProvider), type));
        }

        // Act
        var error = Assert.Throws<InvalidOperationException>(()
            => ((IDbContextOptionsExtension)extension).ApplyServices(services));

        // Assert
        Assert.Contains("singleton", error.Message, StringComparison.Ordinal);
        Assert.Equal(
            kind is "duplicate"
                ? 2
                : 1,
            services.Count(service => service.ServiceType == typeof(GraphReferenceProvider)));
    }

    [Fact]
    public void PopulateDebugInfo_ReferenceType_IsPartOfSharedServiceShapeAndDebugInformation()
    {
        // Arrange
        var extension = NativeExtension();
        var omitted = new GraphOptionsExtension(
            extension.ProviderPolicyType,
            queryExecutorType: extension.QueryExecutorType,
            nativeConventionType: extension.NativeConventionType);

        var debug = new Dictionary<string, string>();

        // Act
        extension.Info.PopulateDebugInfo(debug);
        var equal = extension.Info.ShouldUseSameServiceProvider(omitted.Info);

        // Assert
        Assert.False(equal);
        Assert.False(omitted.Info.ShouldUseSameServiceProvider(extension.Info));
        Assert.Equal(extension.ReferenceProviderType!.FullName, debug["Doka:Graph:ReferenceProvider"]);
    }

    [Fact]
    public void UseMySql_BudgetOverlaysAndParameterlessRegistration_PreserveReferenceSelection()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        GraphOptionsExtension? before = null;

        // Act
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native =>
            {
                native.UseGraphs();
                before = builder.Options.FindExtension<GraphOptionsExtension>();
                native.UseGraphs(options => options.QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 17,
                    }));

                native.UseGraphs();
            });

        var after = builder.Options.FindExtension<GraphOptionsExtension>()!;

        // Assert
        Assert.NotNull(before);
        Assert.Equal(before.ReferenceProviderType, after.ReferenceProviderType);
        Assert.True(before.Info.ShouldUseSameServiceProvider(after.Info));
        Assert.Equal(before.Info.GetServiceProviderHashCode(), after.Info.GetServiceProviderHashCode());
        Assert.Equal(17, after.QueryDefaults!.MaxExaminedTransitions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveReferenceProvider_MissingOrDuplicateResolvedServices_AreRejected(
        bool duplicate
    )
    {
        // Arrange
        var extension = NativeExtension();
        var instance = (GraphReferenceProvider)Activator.CreateInstance(extension.ReferenceProviderType!)!;
        GraphReferenceProvider[] services = duplicate
            ? [instance, instance]
            : [];

        // Act
        var error = Assert.Throws<InvalidOperationException>(()
            => extension.ResolveReferenceProvider(services, "Doka.EntityFrameworkCore.MySql"));

        // Assert
        Assert.Contains("provider", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("matching")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    public void InGraph_ActualExternalEFServiceProvider_PreservesExactlyOneSelectedReferenceService(
        string kind
    )
    {
        // Arrange
        var extension = NativeExtension();
        IServiceCollection services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        var descriptor = services.Single(service => service.ServiceType == typeof(GraphReferenceProvider));

        if (kind is "missing")
        {
            services.Remove(descriptor);
        }
        else if (kind is "duplicate")
        {
            services.Add(descriptor);
        }

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var guard = new OfflineConnectionGuard();
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder
            .UseMySql(
                "Server=127.0.0.1;Database=Offline;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .UseInternalServiceProvider(provider)
            .AddInterceptors(guard);

        using var context = new MappingContext(builder.Options) { Configuration = MappingDefinitions.ConfigureBasic };

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Reference);

        // Assert
        if (kind is "matching")
        {
            Assert.Null(error);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(error);
        }

        Assert.Equal(0, guard.OpenAttempts);
    }

    [Fact]
    public void ResolveReferenceProvider_MissingReferenceSelection_IsLegalForModelOnlyOptionsButCannotBindAReference()
    {
        // Arrange
        var original = NativeExtension();
        var modelOnly = new GraphOptionsExtension(original.ProviderPolicyType);
        var instance = (GraphReferenceProvider)Activator.CreateInstance(original.ReferenceProviderType!)!;

        // Act
        var error = Assert.Throws<InvalidOperationException>(()
            => modelOnly.ResolveReferenceProvider([instance], "Doka.EntityFrameworkCore.MySql"));

        // Assert
        Assert.Null(modelOnly.ReferenceProviderType);
        Assert.Contains("provider", error.Message, StringComparison.Ordinal);
    }

    private static MappingContext ReferenceContext(
        ServiceProvider provider,
        OfflineConnectionGuard guard,
        string database
    ) => new(
        new DbContextOptionsBuilder<MappingContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=" + database + ";UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                static native => native.UseGraphs())
            .UseInternalServiceProvider(provider)
            .AddInterceptors(guard)
            .Options);

    private static GraphOptionsExtension NativeExtension()
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return builder.Options.FindExtension<GraphOptionsExtension>()!;
    }
}
