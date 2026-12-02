namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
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
}
