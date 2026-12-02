namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void UseMySql_AFailedOptionsCallback_DoesNotPublishExtensionOrAdmissionInterceptors()
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<MappingContext>();
        var expected = new InvalidOperationException("Host options failed.");

        // Act
        var error = Record.Exception(() => builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs(_ => throw expected)));

        // Assert
        Assert.Same(expected, error);
        Assert.Null(builder.Options.FindExtension<GraphOptionsExtension>());
        Assert.DoesNotContain(
            builder.Options.FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? [],
            value => value is GraphHostProofSaveAdmissionInterceptor);
    }
}
