namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void ModifyConventions_RepeatedPlugin_PreservesActualNativeInstancesAndBracketsNativeRuntimeConversionOnce()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var conventions = context
            .GetService<IConventionSetBuilder>()
            .CreateConventionSet();

        var plugin = context
            .GetService<IEnumerable<IConventionSetPlugin>>()
            .OfType<GraphConventionSetPlugin>()
            .Single();

        var nativeBefore = conventions
            .ModelFinalizedConventions
            .Where(convention =>
                convention is not GraphModelRuntimeBindingConvention and not GraphModelFinalizedConvention)
            .ToArray();

        var nativeRuntime = conventions.ModelFinalizedConventions.Single(convention =>
            convention is RuntimeModelConvention);

        // Act
        var first = plugin.ModifyConventions(conventions);
        var second = plugin.ModifyConventions(conventions);
        var third = plugin.ModifyConventions(conventions);
        var nativeAfter = conventions
            .ModelFinalizedConventions
            .Where(convention =>
                convention is not GraphModelRuntimeBindingConvention and not GraphModelFinalizedConvention)
            .ToArray();

        var bridgeIndex = conventions.ModelFinalizedConventions.FindIndex(convention =>
            convention is GraphModelRuntimeBindingConvention);

        var runtimeIndex = conventions.ModelFinalizedConventions.IndexOf(nativeRuntime);
        var publicationIndex = conventions.ModelFinalizedConventions.FindIndex(convention =>
            convention is GraphModelFinalizedConvention);

        // Assert
        Assert.Same(conventions, first);
        Assert.Same(conventions, second);
        Assert.Same(conventions, third);
        Assert.Equal(nativeBefore.Length, nativeAfter.Length);
        Assert.All(nativeBefore.Zip(nativeAfter), pair => Assert.Same(pair.First, pair.Second));
        Assert.Single(
            conventions.ModelFinalizingConventions,
            convention =>
                convention is GraphModelFinalizingConvention);

        Assert.Single(conventions.ModelFinalizingConventions, convention => convention is GraphModelCaptureConvention);
        Assert.Single(
            conventions.ModelFinalizedConventions,
            convention =>
                convention is GraphModelRuntimeBindingConvention);

        Assert.Single(conventions.ModelFinalizedConventions, convention => convention is GraphModelFinalizedConvention);
        Assert.Single(
            conventions.ModelFinalizedConventions,
            convention =>
                convention is RuntimeModelConvention);

        Assert.True(bridgeIndex < runtimeIndex);
        Assert.True(runtimeIndex < publicationIndex);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void ModifyConventions_RemovingNativeRuntimeConversionFromAnAlreadyProcessedSet_IsRejectedOnReapplication()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var conventions = context
            .GetService<IConventionSetBuilder>()
            .CreateConventionSet();

        var plugin = context
            .GetService<IEnumerable<IConventionSetPlugin>>()
            .OfType<GraphConventionSetPlugin>()
            .Single();

        var nativeRuntime = conventions.ModelFinalizedConventions.Single(convention =>
            convention is RuntimeModelConvention);

        conventions.ModelFinalizedConventions.Remove(nativeRuntime);

        // Act
        var capturedError = Record.Exception(() => plugin.ModifyConventions(conventions));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(capturedError);

        Assert.Contains("native EF runtime-model convention", error.Message, StringComparison.Ordinal);
        Assert.Single(
            conventions.ModelFinalizedConventions,
            convention =>
                convention is GraphModelRuntimeBindingConvention);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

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
    public void InGraph_ContextsSharingModelAndProvider_KeepTheirOwnDefaultsAndHardLimits()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(
            MappingDefinitions.ConfigureBasic,
            graphOptions: graph => graph
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 90,
                        MaxRetainedSearchStates = 20,
                    })
                .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 70 }));

        using var second = fixture.Create(
            MappingDefinitions.ConfigureBasic,
            graphOptions: graph => graph
                .QueryDefaults(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 8,
                        MaxRetainedSearchStates = 2,
                    })
                .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 7 }));

        // Act
        var firstBinding = first
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Binding;

        var secondBinding = second
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Binding;

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Same(first.GetService<IModelSource>(), second.GetService<IModelSource>());
        Assert.Equal(70, firstBinding.QueryOptions.MaxExaminedTransitions);
        Assert.Equal(20, firstBinding.QueryOptions.MaxRetainedSearchStates);
        Assert.Equal(7, secondBinding.QueryOptions.MaxExaminedTransitions);
        Assert.Equal(2, secondBinding.QueryOptions.MaxRetainedSearchStates);
        Assert.NotSame(firstBinding.Context, secondBinding.Context);
    }

    [Fact]
    public void ToQueryString_OrdinaryHost_FiltersUseCurrentTenantEvenWhenGraphDescriptorsAreShared()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic, hostFilters: true);
        first.TenantId = 101;

        using var second = fixture.Create(MappingDefinitions.ConfigureBasic, hostFilters: true, model: first.Model);
        second.TenantId = 202;

        // Act
        var firstSql = first
            .Set<BasicNode>()
            .ToQueryString();

        var secondSql = second
            .Set<BasicNode>()
            .ToQueryString();

        var firstDescriptor = OfflineModelFixture.Descriptor<BasicGraph>(first);
        var secondDescriptor = OfflineModelFixture.Descriptor<BasicGraph>(second);

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Same(firstDescriptor, secondDescriptor);
        Assert.Contains("101", firstSql, StringComparison.Ordinal);
        Assert.Contains("202", secondSql, StringComparison.Ordinal);
        Assert.NotEqual(firstSql, secondSql);
    }

    /// <summary>Rejects each independently invalid native policy selection before execution.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvePolicy_MissingNativePolicyOrWrongActualProvider_IsRejected(
        bool wrongProvider
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var options = context.GetService<IDbContextOptions>();
        var extension = options.FindExtension<GraphOptionsExtension>()!;
        var actual = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var provider = context.GetService<IDatabaseProvider>();

        // Act
        var captured = Record.Exception(() => extension.ResolvePolicy(
            wrongProvider
                ? actual
                : [],
            wrongProvider
                ? new ForeignDatabaseProvider()
                : provider,
            options));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(captured);
        Assert.Contains("actual native", error.Message, StringComparison.Ordinal);
        var registration = Assert.Single(actual);
        Assert.Equal(
            "Doka.EntityFrameworkCore.MySql",
            registration
                .ProviderName);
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

    [Fact]
    public void ApplyServices_NativeConventionServices_AreScopedIdempotentAndPreserveOtherPlugins()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddScoped<IConventionSetPlugin, ForeignConventionPlugin>();
        var extension = NativeExtension();

        // Act
        ((IDbContextOptionsExtension)extension).ApplyServices(services);
        ((IDbContextOptionsExtension)extension).ApplyServices(services);

        var plugins = services
            .Where(service => service.ServiceType == typeof(IConventionSetPlugin))
            .ToArray();

        // Assert
        Assert.Equal(3, plugins.Length);
        Assert.All(plugins, service => Assert.Equal(ServiceLifetime.Scoped, service.Lifetime));
        Assert.Single(plugins, service => service.ImplementationType == typeof(ForeignConventionPlugin));
        Assert.Single(plugins, service => service.ImplementationType == typeof(GraphConventionSetPlugin));
        Assert.Single(plugins, service => service.ImplementationType == extension.NativeConventionType);
    }

    [Theory]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Transient)]
    public void ApplyServices_ConflictingNativeConventionLifetime_IsRejected(
        ServiceLifetime lifetime
    )
    {
        // Arrange
        var extension = NativeExtension();
        IServiceCollection services = new ServiceCollection();
        services.Add(new ServiceDescriptor(typeof(IConventionSetPlugin), extension.NativeConventionType!, lifetime));

        // Act
        var capturedError = Record.Exception(() =>
            ((IDbContextOptionsExtension)extension).ApplyServices(services));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(capturedError);

        Assert.Contains("must be scoped", error.Message, StringComparison.Ordinal);
        Assert.Single(services, service => service.ImplementationType == extension.NativeConventionType);
    }

    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IConventionSetPlugin))]
    [InlineData(typeof(AbstractConventionPlugin))]
    public void Constructor_NativeConventionRegistration_RequiresAConcretePlugin(
        Type type
    )
    {
        // Arrange
        var extension = NativeExtension();

        // Act
        var capturedError = Record.Exception(() =>
            new GraphOptionsExtension(extension.ProviderPolicyType, nativeConventionType: type));

        // Assert
        var error = Assert.IsType<ArgumentException>(capturedError);

        Assert.Equal("nativeConventionType", error.ParamName);
    }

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

    [Fact]
    public void PopulateDebugInfo_NativeConvention_ChangesServiceIdentityAndHasDiagnosticShapeInformation()
    {
        // Arrange
        var extension = NativeExtension();
        var withoutNative = new GraphOptionsExtension(
            extension.ProviderPolicyType,
            queryExecutorType: extension.QueryExecutorType,
            referenceProviderType: extension.ReferenceProviderType);

        var debugInfo = new Dictionary<string, string>();

        // Act
        extension.Info.PopulateDebugInfo(debugInfo);
        var sameServices = extension.Info.ShouldUseSameServiceProvider(withoutNative.Info);

        // Assert
        Assert.False(sameServices);
        Assert.False(withoutNative.Info.ShouldUseSameServiceProvider(extension.Info));
        Assert.Equal(extension.NativeConventionType!.FullName, debugInfo["Doka:Graph:NativeConvention"]);
    }

    private static GraphOptionsExtension NativeExtension()
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            provider => provider.UseGraphs());

        return builder.Options.FindExtension<GraphOptionsExtension>()!;
    }

    private abstract class AbstractConventionPlugin : IConventionSetPlugin
    {
        public abstract ConventionSet ModifyConventions(
            ConventionSet conventionSet
        );
    }

    private sealed class ForeignConventionPlugin : IConventionSetPlugin
    {
        public ConventionSet ModifyConventions(
            ConventionSet conventionSet
        ) => conventionSet;
    }

    private sealed class CallbackFailure : Exception;

    private sealed class ForeignDatabaseProvider : IDatabaseProvider
    {
        public string Name => "Unrelated.Provider";
        public string Version => "1.0.0";

        public bool IsConfigured(
            IDbContextOptions options
        ) => true;
    }
}
