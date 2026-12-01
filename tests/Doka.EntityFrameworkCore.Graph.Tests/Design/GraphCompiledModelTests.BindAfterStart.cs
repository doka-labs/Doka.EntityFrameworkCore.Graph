namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    [Fact]
    public async Task BindAfterStart_SeparateContexts_ShareOneSuccessfulCompiledFixedKeyReconstruction()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(
            MappingDefinitions.ConfigureFixed,
            conventions: conventions => conventions
                .Properties<FamilyId>()
                .HaveConversion<CountedFamilyIdConverter>());

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.SharedCompiledBinding",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadGeneratedModel(result.Load());
        await using var first = fixture.Create(model: model);
        await using var second = fixture.Create(model: model);
        var firstModel = first.Model;
        var secondModel = second.Model;
        var key = new FamilyId(Guid.Empty);
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        FixedKeyReconstructionProbe.Reset();

        async Task<GraphScope<FamilyId, long, SimpleEdgeKey<long>>> BindAfterStart(
            MappingContext context,
            CancellationToken cancellationToken
        )
        {
            await start
                .Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            return context
                .Graph<FixedGraph>()
                .InGraph(key);
        }

        // Act
        var firstBinding = BindAfterStart(first, TestContext.Current.CancellationToken);
        var secondBinding = BindAfterStart(second, TestContext.Current.CancellationToken);

        start.SetResult(true);
        var scopes = await Task.WhenAll(firstBinding, secondBinding);
        var cached = GraphModelMapping.Get(model, typeof(FixedGraph));
        var calls = FixedKeyReconstructionProbe.Calls;
        _output.WriteLine("Compiled shared-model fixed-key reconstructions: " + calls);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Same(model, firstModel);
        Assert.Same(model, secondModel);
        Assert.NotSame(first, second);
        Assert.Same(first, scopes[0].Binding.Context);
        Assert.Same(second, scopes[1].Binding.Context);
        Assert.NotSame(scopes[0].Binding, scopes[1].Binding);
        Assert.Same(scopes[0].Binding.Descriptor, scopes[1].Binding.Descriptor);
        Assert.Same(scopes[0].Binding.Descriptor, cached);
        Assert.Equal(key, Assert.IsType<FamilyId>(cached.FixedInstanceKey?.UntypedValue));
        Assert.Equal(key, scopes[0].Reference.Key);
        Assert.Equal(key, scopes[1].Reference.Key);
        Assert.Equal(1, calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
