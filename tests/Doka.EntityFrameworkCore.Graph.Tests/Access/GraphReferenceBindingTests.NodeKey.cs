namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    [Fact]
    public void NodeKey_OrdinaryUnicodeTextScope_AcceptsIdenticalProviderValuesWithoutDeclaringAliasEquality()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => ConfigureText(model, false));
        using var second = fixture.Create(model => ConfigureText(model, false));
        var source = first
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = second
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var actual = consumer.NodeKey(node);

        // Assert
        Assert.Equal(17, actual);
        Assert.Equal(source.Reference, consumer.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_ANonexactUndeclaredTextComparison_IsUnknownRatherThanAFalseForeignIdentity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureText(model, false));
        var source = context
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<TextReferenceGraph>()
            .InGraph("ALPHA");

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("ALPHA", true)]
    [InlineData("beta", false)]
    public void NodeKey_ASameClrHostKeyComparer_IsConsumedOnTheActualProviderValues(
        string actual,
        bool same
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureText(model, true));
        var source = context
            .Graph<TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<TextReferenceGraph>()
            .InGraph(actual);

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var error = Record.Exception(() => consumer.NodeKey(node));

        // Assert
        if (same)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(
                "reference",
                Assert.IsType<ArgumentException>(error)
                    .ParamName);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_IndependentContexts_AcceptTheSameCompleteGraphWithoutOpeningConnections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var second = fixture.Create(MappingDefinitions.ConfigureBasic);
        var key = Guid.NewGuid();
        var source = first
            .Graph<BasicGraph>()
            .InGraph(key);

        var target = second
            .Graph<BasicGraph>()
            .InGraph(key);

        var node = new NodeReference<Guid, long>(source.Reference, 123);

        // Act
        var actual = target.NodeKey(node);

        // Assert
        Assert.Equal(123, actual);
        Assert.Equal(source.Reference, target.Reference);
        Assert.NotEqual(new GraphReference<Guid>(key), source.Reference);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("instance")]
    [InlineData("definition")]
    public void NodeKey_CheckedExtraction_RejectsAnIncompatibleGraphReference(
        string kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic);
        using var second = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            if (kind is "definition")
            {
                model.HasGraph<ForeignReferenceGraph>(graph =>
                {
                    graph.IsDirected();
                    graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BasicNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));

                    graph.Edges<BasicEdge>(edge => edge
                        .HasGraphKey(row => row.GraphId)
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            }
        });

        var key = Guid.NewGuid();
        var scope = first
            .Graph<BasicGraph>()
            .InGraph(key);

        var other = kind switch
        {
            "relative" => new GraphReference<Guid>(key),
            "definition" => second
                .Graph<ForeignReferenceGraph>()
                .InGraph(key)
                .Reference,
            _ => second
                .Graph<BasicGraph>()
                .InGraph(Guid.NewGuid())
                .Reference,
        };

        var node = new NodeReference<Guid, long>(other, 5);

        // Act
        var error = Assert.Throws<ArgumentException>(() => scope.NodeKey(node));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_ExplicitKey_ReuseIsLocalAndDoesNotRecoverStrippedReferenceHistory()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var relative = new NodeReference<Guid, long>(new GraphReference<Guid>(Guid.NewGuid()), 31);
        var local = new NodeReference<Guid, long>(scope.Reference, relative.Key);

        // Act
        var key = scope.NodeKey(local);

        // Assert
        Assert.Equal(31, key);
        Assert.NotEqual(relative.Graph, local.Graph);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_DefaultValueTypeNodeReference_RemainsRelativeAndCannotBypassTheDomainCheck()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        // Act
        var error = Assert.Throws<ArgumentException>(() => scope.NodeKey(default));

        // Assert
        Assert.Equal("reference", error.ParamName);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void NodeKey_CheckedExtractionAfterDisposal_RejectsTheOriginalFacade()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var node = new NodeReference<Guid, long>(scope.Reference, 5);
        context.Dispose();

        // Act
        var error = Record.Exception(() => scope.NodeKey(node));

        // Assert
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
