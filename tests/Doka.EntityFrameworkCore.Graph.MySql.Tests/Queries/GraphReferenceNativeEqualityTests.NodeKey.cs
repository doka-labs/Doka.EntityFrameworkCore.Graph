namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceNativeEqualityTests
{
    [Theory]
    [MemberData(nameof(MissingPreferredDeclarations))]
    public async Task NodeKey_AllActualDeclarations_AreNormalizedWhenThePreferredSourceHasNone(
        string target,
        bool conflict
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                conflict
                    ? "preferred-missing-conflict"
                    : "preferred-missing"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));
        var firstHash = comparison.QualifiedComparer?.GetHashCode(source.Reference.Key);
        var secondHash = comparison.QualifiedComparer?.GetHashCode(consumer.Reference.Key);

        // Assert
        Assert.True(expected);
        Assert.Null(
            consumer.Binding.Descriptor.Sources.Single(item => item.Kind is GraphSourceKind.Instance)
                .GraphKey!.Components[0].Comparison);

        if (conflict)
        {
            Assert.Equal(GraphSupportStatus.Unsupported, comparison.Support.Status);
            Assert.Equal(
                "GraphInstanceComparisonConflict",
                Assert.Single(comparison.Support.Requirements)
                    .Code);

            Assert.IsType<GraphQueryException>(error);
            Assert.Null(comparison.QualifiedComparer);
        }
        else
        {
            Assert.Equal(GraphSupportStatus.Supported, comparison.Support.Status);
            Assert.Null(error);
            Assert.NotNull(comparison.QualifiedComparer);
            Assert.Equal(firstHash, secondHash);
        }

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_DefaultUnicodeCiIdenticalKeys_WorkWithoutAnAliasComparerOrReferenceIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var key = new TextKey("same");
        var source = first
            .Graph<TextGraph>()
            .InGraph(key);

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(key);

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var result = consumer.NodeKey(reference);
        var copied = consumer.Reference;

        // Assert
        Assert.Equal(17, result);
        Assert.Equal(source.Reference, copied);
        Assert.Equal(GraphSupportStatus.Undetermined, comparison.Support.Status);
        Assert.Null(comparison.QualifiedComparer);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(UnknownAliases))]
    public async Task NodeKey_UnknownNonexactUnicodeAliases_AreNotReportedAsForeignInstances(
        string target,
        string left,
        string right
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "unknown"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var expected = await NativeEqualAsync(first, left, right, "utf8mb4_unicode_ci", cancellationToken);
        var source = first
            .Graph<TextGraph>()
            .InGraph(new TextKey(left));

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(new TextKey(right));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(reference));

        // Assert
        Assert.True(expected);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(UnknownAliases))]
    public async Task NodeKey_DeclaredProviderEquality_MatchesUnicodeCaseAccentAndPaddingWithEqualHashes(
        string target,
        string left,
        string right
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

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();
        var expected = await NativeEqualAsync(first, left, right, "utf8mb4_unicode_ci", cancellationToken);
        var source = first
            .Graph<TextGraph>()
            .InGraph(new TextKey(left));

        var consumer = second
            .Graph<TextGraph>()
            .InGraph(new TextKey(right));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        var comparer = Assert.IsType<IEqualityComparer<TextKey>>(comparison.QualifiedComparer, exactMatch: false);
        using var observation = database.Probe.Observe();

        // Act
        var key = consumer.NodeKey(reference);
        var equal = comparer.Equals(source.Reference.Key, consumer.Reference.Key);
        var firstHash = comparer.GetHashCode(source.Reference.Key);
        var secondHash = comparer.GetHashCode(consumer.Reference.Key);

        // Assert
        Assert.True(expected);
        Assert.Equal(17, key);
        Assert.True(equal);
        Assert.Equal(firstHash, secondHash);
        Assert.Equal(GraphSupportStatus.Supported, comparison.Support.Status);
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_QualifiedNoPadBinaryProfile_PreservesAGenuinelyDistinctSuffix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var noPad = MariaDbTarget
            .Selected()
            .Single(profile => profile.Alias == target)
            .IsMariaDb
            ? "utf8mb4_nopad_bin"
            : "utf8mb4_0900_bin";

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "nopad", noPad),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "a", "a ", noPad, cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("a"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("a "));

        var reference = new NodeReference<TextKey, long>(source.Reference, 17);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(reference));

        // Assert
        Assert.False(expected);
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_AModelOnlyVoComparer_DoesNotBecomeAProviderStringContract(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "model"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var descriptor = consumer.Binding.Descriptor;
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.True(expected);
        Assert.IsType<GraphQueryException>(error);
        Assert.All(descriptor.Sources, mappedSource => Assert.Null(mappedSource.GraphKey!.Components[0].Comparison));
        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_FirstPrincipalProviderProvenance_IsRetainedWithoutDuplicateLocalDeclarations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "inherited"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var keys = consumer
            .Binding
            .Descriptor
            .Sources
            .Select(item => item.GraphKey!)
            .ToArray();

        using var observation = database.Probe.Observe();

        // Act
        var actual = consumer.NodeKey(node);

        // Assert
        Assert.True(expected);
        Assert.Equal(1, actual);
        Assert.All(
            keys,
            key =>
            {
                var declaration = Assert.IsType<GraphKeyComparisonDescriptor>(key.Components[0].Comparison);
                Assert.Equal(GraphKeyComparisonChannel.Provider, declaration.Channel);
                Assert.Equal(typeof(TextInstance).FullName, declaration.Declaration.EntityName);
                Assert.Equal(nameof(TextInstance.Id), declaration.Declaration.Name);
            });

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task NodeKey_ContradictoryDeclaredSourceComparisons_CannotSelectAConvenientFirstProfile(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "conflict"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var expected = await NativeEqualAsync(context, "Caf\u00e9", "CAFE", "utf8mb4_unicode_ci", cancellationToken);
        var source = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("Caf\u00e9"));

        var consumer = context
            .Graph<TextGraph>()
            .InGraph(new TextKey("CAFE"));

        var node = new NodeReference<TextKey, long>(source.Reference, 1);
        var comparison = new MySqlGraphReferenceProvider().GetGraphReferenceComparison<TextKey>(
            consumer.Binding.Descriptor);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.True(expected);
        Assert.Equal(GraphSupportStatus.Unsupported, comparison.Support.Status);
        Assert.Null(comparison.QualifiedComparer);
        Assert.IsType<GraphQueryException>(error);
        Assert.Empty(database.Probe.Commands);
    }
}
