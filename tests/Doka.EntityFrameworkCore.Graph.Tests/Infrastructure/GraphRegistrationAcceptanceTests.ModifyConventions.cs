namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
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
}
