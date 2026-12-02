namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public async Task WhenAll_ConcurrentGeneratedIndexAndTypedRequests_JoinCompleteSingleDescriptorInstances()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, "host"));
        using var compiler = new GraphCompilerDriver();
        var result = await compiler.CompileAsync(
            Generate(ordinary, "GraphAcceptance.ConcurrentProofIndex"),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = fixture.Create(model: ReadModel(result.Load()));
        var model = context.Model;

        // Act
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 32)
                .Select(index => Task.Run(() =>
                {
                    if ((index & 1) == 0)
                    {
                        _ = GraphModelMapping.Get(model, typeof(SelectedGraph));
                    }

                    return GraphModelMapping.GetHostProofIndex(model);
                })));

        var descriptor = GraphModelMapping.Get(model, typeof(SelectedGraph));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.All(
            results,
            index =>
            {
                Assert.Same(results[0], index);
                Assert.Same(descriptor, Assert.Single(index.Definitions));
                Assert.NotEmpty(index.Entities);
                Assert.All(index.Entities, entity => Assert.NotEmpty(entity.Properties));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
