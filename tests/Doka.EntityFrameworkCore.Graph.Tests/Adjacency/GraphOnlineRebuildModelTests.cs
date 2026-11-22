namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Protects explicit online schema selection and actual generated-model parity.</summary>
public sealed class GraphOnlineRebuildModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetService_OnlineSchema_IsExplicitAndRuntimeParityPreservesItsExactNativeTuple(
        bool online
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage =>
            {
                storage.ToTables("OptionalOnline");

                if (online)
                {
                    storage.EnableOnlineRebuild();
                }
            }));
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var descriptor = GraphModelMapping.Get(design, typeof(BasicGraph));
        var runtime = GraphModelMapping.Get(context.Model, typeof(BasicGraph));
        var header = design.FindEntityType(
            descriptor.Adjacency!.Tables
                .Single(table => table.Role is GraphAdjacencyTableRole.Scope)
                .EntityName)!;

        var token = header.FindProperty("OnlineToken");

        // Assert
        Assert.Equal(online, descriptor.Adjacency.Declaration.OnlineRebuild);
        Assert.Equal(online, runtime.Adjacency!.Declaration.OnlineRebuild);
        Assert.Equal(descriptor.StorageShape, runtime.StorageShape);
        Assert.Equal(online, token is not null);
        Assert.Equal(online, header.FindProperty("OnlineGeneration") is not null);
        Assert.Equal(online, header.FindProperty("OnlinePreviousGeneration") is not null);
        Assert.Equal(online, header.FindProperty("OnlinePhase") is not null);
        Assert.Equal(online, header.FindProperty("OnlineRevision") is not null);
        Assert.Equal(
            online,
            header
                .GetCheckConstraints()
                .Any(check =>
                    check.Sql.Contains("OnlinePhase", StringComparison.Ordinal)));

        if (token is not null)
        {
            Assert.Equal("binary(32)", token.GetColumnType());
            Assert.True(token.IsNullable);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task CompileAsync_ActualGeneratedModel_PreservesOnlineOptInAndNativeColumns()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage
                .ToTables("CompiledOnline")
                .EnableOnlineRebuild()));
        });

        await using var services = GraphModelParityTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.Online",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options);

        // Act
        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Output);
        }

        await using var restored = fixture.Create(model: GraphCompiledModelTests.ReadGeneratedModel(result.Load()));
        var before = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var after = OfflineModelFixture.Descriptor<BasicGraph>(restored);

        // Assert
        Assert.True(after.Adjacency!.Declaration.OnlineRebuild);
        Assert.Equal(before.StorageShape, after.StorageShape);
        var header = restored.Model.FindEntityType(
            after.Adjacency.Tables
                .Single(table => table.Role is GraphAdjacencyTableRole.Scope)
                .EntityName)!;

        Assert.Equal("binary(32)", header.FindProperty("OnlineToken")!.GetColumnType());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
