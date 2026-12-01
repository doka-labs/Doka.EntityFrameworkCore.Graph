namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Get_ResultProtocolEnumProducerAndValidator_ShareTheNativeNumericMapping(
        bool installed
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_result_metadata;User ID=unused",

                // WHY: This numeric metadata control shares the retained profile, not an obsolete patch input.
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("ResultProtocol"));
                }
            },
        };

        // Act
        var definition = GraphModelMapping.Get(context.Model, typeof(NativeDirectedGraph));
        var result = definition.Workset.RequireResult(definition);
        var direct = result.FindProperty("Direct")!;
        var kind = result.FindProperty("Kind")!.GetRelationalTypeMapping();
        var effect = result.FindProperty("EffectKind")!.GetRelationalTypeMapping();

        // Assert
        Assert.Equal(typeof(int), kind.Converter!.ProviderClrType);
        Assert.Equal(typeof(int), effect.Converter!.ProviderClrType);
        Assert.Equal(typeof(int), direct.ClrType);
        Assert.False(direct.IsNullable);

        if (installed)
        {
            Assert.All(
                definition.Workset.InstalledResultEntities,
                role =>
                {
                    Assert.Equal(typeof(int), role.FindProperty("Direct")!.ClrType);
                    Assert.False(role.FindProperty("Direct")!.IsNullable);
                });
        }

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
