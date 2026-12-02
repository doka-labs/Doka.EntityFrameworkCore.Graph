namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceNativeEqualityTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Equals_TheQualifiedUnicodeProviderProfile_RejectsANativeDistinctInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "provider"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "same", "b", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("same"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("b"));

        var node = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);
        using var observation = database.Probe.Observe();

        // Act
        var equal = comparer.Equals(source.Reference.Key, consumer.Reference.Key);
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.False(expected);
        Assert.False(equal);
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Equals_AnIndependentNativeOracle_ExposesAFalseOpaqueHostComparisonAssertion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "wrong"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var scope = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            scope.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);

        // Act
        var asserted = comparer.Equals(new TextKey("Caf\u00e9"), new TextKey("CAFE"));

        // Assert
        Assert.True(expected);
        Assert.False(asserted);

        // WHY: An opaque Host assertion is not a runtime theorem. This mismatched test profile
        // deliberately fails the independent oracle and must never be cited as native qualification.
        Assert.NotEqual(expected, asserted);
    }
}
