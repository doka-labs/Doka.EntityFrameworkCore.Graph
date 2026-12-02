namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OperationalFacts_NativeOperationalTransport_StaysSeparateFromLogicalPropertiesInGeneratedModels(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = CreateChar36Context(fixture, installed);
        using var compiler = new GraphCompilerDriver();
        var sources = Generate(ordinary, "GraphAcceptance.NeutralOperations");

        // Act
        var before = OperationalFacts(ordinary.Model);
        var result = await compiler.CompileAsync(
            sources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var model = ReadModel(result.Load());
        await using var context = CreateChar36Context(fixture, installed, model);
        var after = OperationalFacts(context.Model);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(before);
        Assert.Equal(before, after);
        Assert.All(
            after,
            fact =>
            {
                Assert.Equal(typeof(Guid), fact.Logical);
                Assert.Equal(typeof(Guid), fact.PropertyProvider);
                Assert.Null(fact.PropertyConverter);
                Assert.Equal(typeof(string), fact.NativeProvider);
                Assert.Equal("char(36)", fact.StoreType);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
