namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Fact]
    public void UseMySql_NativeRegistration_RejectsAPreviouslySelectedForeignReferenceService()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        var builder = new DbContextOptionsBuilder<NativeContext>();
        var foreign = new GraphOptionsExtension(
            original.ProviderPolicyType,
            queryExecutorType: original.QueryExecutorType,
            nativeConventionType: original.NativeConventionType,
            referenceProviderType: typeof(ForeignGraphReferenceProvider));

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(foreign);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => builder.UseMySql(
            "Server=127.0.0.1;Database=GraphReferences;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs()));

        // Assert
        Assert.Contains("Only one", error.Message, StringComparison.Ordinal);
        Assert.Same(foreign, builder.Options.FindExtension<GraphOptionsExtension>());
    }
}
