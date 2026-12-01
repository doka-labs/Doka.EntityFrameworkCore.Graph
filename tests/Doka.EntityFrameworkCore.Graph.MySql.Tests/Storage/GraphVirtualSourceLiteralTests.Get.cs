namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphVirtualSourceLiteralTests
{
    /// <summary>Rejects missing or mismatched native anchors without opening a database connection.</summary>
    [Theory]
    [InlineData("missing-anchor")]
    [InlineData("wrong-store-type")]
    public async Task Get_GeneratedVirtualLiteral_RequiresItsQualifiedNativeAnchor(
        string variant
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=unused;User=root",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        await using var ordinary = new NativeContext(options) { Configuration = Configure };
        using var compiler = new GraphCompilerDriver();
        var model = await GenerateAsync(
            ordinary,
            compiler,
            manifest =>
            {
                var native = manifest[1]![0]![12]![0]![5]![2]![0]![6]!;

                if (variant is "missing-anchor")
                {
                    native[7] = null;
                }
                else
                {
                    native[0] = "varchar(40)";
                }
            },
            operationCancellationToken: TestContext.Current.CancellationToken);

        await using var restored = new NativeContext(
            new DbContextOptionsBuilder<NativeContext>(options)
                .UseModel(model)
                .Options);

        // Act
        // WHY: Record.Exception completes this model-binding check before the reconstructed context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.Get(restored.Model, typeof(VirtualGraph)));

        // Assert
        var rejected = Assert.IsType<GraphMappingException>(failure);

        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("qualified native scalar alternative", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            ordinary.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            restored.Database.GetDbConnection()
                .State);
    }
}
