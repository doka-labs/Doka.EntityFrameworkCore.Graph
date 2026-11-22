namespace Doka.Graph.Tests;

/// <summary>Checks complete original-edge orientations and the shared structural validation boundary.</summary>
public sealed class GraphArcSetTests
{
    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false, false, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false, true, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true, false, 1)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true, true, 1)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false, false, 2)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false, true, 2)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true, false, 1)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true, true, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false, false, 2)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false, true, 2)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true, false, 1)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true, true, 1)]
    public void Create_CompleteOrientations_PreserveTheOriginalBeforeAnyReverse(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isSelf,
        bool isMultigraph,
        int expectedCount
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: isSelf, isMultigraph: isMultigraph);

        // Act
        var arcs = GraphArcSet.Create(rules, edgeKind, isSelf);
        var originalIsReversed = arcs.IsReversed(0);
        var secondIsReversed = arcs.Count > 1
            ? arcs.IsReversed(1)
            : (bool?)null;

        // Assert
        Assert.Equal(expectedCount, arcs.Count);
        Assert.False(originalIsReversed);
        Assert.Equal(
            expectedCount is 2
                ? true
                : null,
            secondIsReversed);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true)]
    public void Create_ForbiddenSelfLoop_CannotProduceAnArcSet(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isMultigraph
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, isMultigraph: isMultigraph);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, edgeKind, isSelf: true));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, true)]
    public void Create_IncompatibleKind_PrecedesQualifiedSelfRejection(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool isSelf
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, edgeKind, isSelf));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The edge kind is not permitted by the graph definition.", graphError.Message);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(int.MaxValue, false)]
    [InlineData(int.MaxValue, true)]
    public void Create_UnknownKind_PrecedesQualifiedSelfRejection(
        int rawKind,
        bool isSelf
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed);

        // Act
        var error = Record.Exception(() => GraphArcSet.Create(rules, (EdgeKind)rawKind, isSelf));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
    }

    [Fact]
    public void Create_MissingRules_PrecedesInvalidKind()
    {
        // Arrange
        const EdgeKind invalidKind = (EdgeKind)17;

        // Act
        // WHY: Intentionally violate the annotated caller contract to check the runtime boundary.
        var error = Record.Exception(() => GraphArcSet.Create(null!, invalidKind, isSelf: true));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("rules", nullError.ParamName);
    }

    [Theory]
    [InlineData(EdgeKind.Directed, false, -1)]
    [InlineData(EdgeKind.Directed, false, 1)]
    [InlineData(EdgeKind.Directed, false, int.MaxValue)]
    [InlineData(EdgeKind.Undirected, false, -1)]
    [InlineData(EdgeKind.Undirected, false, 2)]
    [InlineData(EdgeKind.Undirected, false, int.MaxValue)]
    [InlineData(EdgeKind.Undirected, true, 1)]
    public void IsReversed_CreatedSet_RejectsIndicesOutsideItsCompleteCount(
        EdgeKind edgeKind,
        bool isSelf,
        int index
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed, allowSelfLoops: true);
        var arcs = GraphArcSet.Create(rules, edgeKind, isSelf);

        // Act
        var error = Record.Exception(() => arcs.IsReversed(index));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("index", rangeError.ParamName);
    }

    [Fact]
    public void GraphArcSet_DefaultSet_IsEmpty()
    {
        // Arrange
        var arcs = default(GraphArcSet);

        // Act
        var count = arcs.Count;

        // Assert
        Assert.Equal(0, count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void IsReversed_DefaultSet_HasNoReadableOrientation(
        int index
    )
    {
        // Arrange
        var arcs = default(GraphArcSet);

        // Act
        var error = Record.Exception(() => arcs.IsReversed(index));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("index", rangeError.ParamName);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void Create_AdapterQualifiedEquality_DeterminesUndirectedExpansion(
        bool ignoreCase,
        int expectedCount
    )
    {
        // Arrange
        var comparer = ignoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        var isSelf = comparer.Equals("Member", "MEMBER");
        var rules = new GraphRules(GraphKind.Undirected, allowSelfLoops: true);

        // Act
        var arcs = GraphArcSet.Create(rules, EdgeKind.Undirected, isSelf);

        // Assert
        Assert.Equal(expectedCount, arcs.Count);
        Assert.False(arcs.IsReversed(0));
    }

    [Theory]
    [InlineData(null, null, "source")]
    [InlineData(null, "target", "source")]
    [InlineData("source", null, "target")]
    public void ValidateEdge_PublicNullEndpoints_PrecedeKindValidationAndComparer(
        string? source,
        string? target,
        string expectedParameter
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        // WHY: Intentionally violate the annotated caller contract to check endpoint precedence.
        var error = Record.Exception(() => rules.ValidateEdge(source!, target!, (EdgeKind)17, comparer));

        // Assert
        var nullError = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal(expectedParameter, nullError.ParamName);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void ValidateEdge_PublicUnknownKind_DoesNotInvokeComparer(
        int rawKind,
        bool allowSelfLoops
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Mixed, allowSelfLoops: allowSelfLoops);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", "same", (EdgeKind)rawKind, comparer));

        // Assert
        var rangeError = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("kind", rangeError.ParamName);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Directed, true)]
    public void ValidateEdge_PublicIncompatibleKind_DoesNotInvokeComparer(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool allowSelfLoops
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: allowSelfLoops);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", "same", edgeKind, comparer));

        // Assert
        var graphError = Assert.IsType<GraphException>(error);
        Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
        Assert.Equal("The edge kind is not permitted by the graph definition.", graphError.Message);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, "same")]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, "different")]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, "same")]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, "different")]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, "same")]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, "different")]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, "same")]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, "different")]
    public void ValidateEdge_PublicAllowedSelfLoops_NeverInvokeComparer(
        GraphKind graphKind,
        EdgeKind edgeKind,
        string target
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind, allowSelfLoops: true);
        var comparer = new CountingComparer(failure: new InvalidOperationException("Unexpected comparison."));

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("same", target, edgeKind, comparer));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Directed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed, true)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, false)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected, true)]
    public void ValidateEdge_PublicForbiddenSelfLoopPolicy_InvokesQualifiedEqualityExactlyOnce(
        GraphKind graphKind,
        EdgeKind edgeKind,
        bool qualifiedIsSelf
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);
        var comparer = new CountingComparer(qualifiedIsSelf);

        // Act
        var error = Record.Exception(() =>
            rules.ValidateEdge("original-source", "original-target", edgeKind, comparer));

        // Assert
        if (qualifiedIsSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }

        Assert.Equal(1, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
        Assert.Equal("original-source", comparer.LastSource);
        Assert.Equal("original-target", comparer.LastTarget);
    }

    [Theory]
    [InlineData(GraphKind.Directed, EdgeKind.Directed)]
    [InlineData(GraphKind.Undirected, EdgeKind.Undirected)]
    [InlineData(GraphKind.Mixed, EdgeKind.Directed)]
    [InlineData(GraphKind.Mixed, EdgeKind.Undirected)]
    public void ValidateEdge_PublicQualifiedComparerFailure_PreservesItsIdentity(
        GraphKind graphKind,
        EdgeKind edgeKind
    )
    {
        // Arrange
        var rules = new GraphRules(graphKind);
        var marker = new InvalidOperationException("Qualified equality failed.");
        var comparer = new CountingComparer(failure: marker);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("source", "target", edgeKind, comparer));

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(1, comparer.EqualsCalls);
        Assert.Equal(0, comparer.HashCalls);
    }

    [Theory]
    [InlineData("Member", true)]
    [InlineData("MEMBER", false)]
    public void ValidateEdge_PublicNullComparer_UsesDefaultClrEquality(
        string target,
        bool expectedSelf
    )
    {
        // Arrange
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge("Member", target, EdgeKind.Directed, comparer: null));

        // Assert
        if (expectedSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Theory]
    [InlineData("MEMBER", 7, true)]
    [InlineData("Group", 7, false)]
    [InlineData("MEMBER", 8, false)]
    public void ValidateEdge_PublicQualifiedEquality_IncludesTheCompleteResourceKey(
        string targetKind,
        int targetId,
        bool expectedSelf
    )
    {
        // Arrange
        var source = new ResourceKey("Member", 7);
        var target = new ResourceKey(targetKind, targetId);
        var comparer = new ResourceComparer();
        var rules = new GraphRules(GraphKind.Directed);

        // Act
        var error = Record.Exception(() => rules.ValidateEdge(source, target, EdgeKind.Directed, comparer));

        // Assert
        if (expectedSelf)
        {
            var graphError = Assert.IsType<GraphException>(error);
            Assert.Equal(GraphErrorCode.InvalidData, graphError.Code);
            Assert.Equal("The graph definition does not permit stored self-loops.", graphError.Message);
        }
        else
        {
            Assert.Null(error);
        }

        Assert.Equal(1, comparer.EqualsCalls);
    }

    /// <summary>Counts equality evaluation and fails unexpected hashing without adding ordering semantics.</summary>
    private sealed class CountingComparer : IEqualityComparer<string>
    {
        private readonly Exception? _failure;
        private readonly bool _isSelf;

        internal CountingComparer(
            bool isSelf = false,
            Exception? failure = null
        )
        {
            _isSelf = isSelf;
            _failure = failure;
        }

        internal int EqualsCalls { get; private set; }

        internal int HashCalls { get; private set; }

        internal string? LastSource { get; private set; }

        internal string? LastTarget { get; private set; }

        public bool Equals(
            string? x,
            string? y
        )
        {
            EqualsCalls++;
            LastSource = x;
            LastTarget = y;

            if (_failure is not null)
            {
                throw _failure;
            }

            return _isSelf;
        }

        public int GetHashCode(
            string obj
        )
        {
            HashCalls++;
            throw new InvalidOperationException("Structural validation must not hash an endpoint.");
        }
    }

    private readonly record struct ResourceKey(
        string Kind,
        int Id
    );

    /// <summary>Qualifies the whole key; equal local IDs in different resource kinds remain distinct.</summary>
    private sealed class ResourceComparer : IEqualityComparer<ResourceKey>
    {
        internal int EqualsCalls { get; private set; }

        public bool Equals(
            ResourceKey x,
            ResourceKey y
        )
        {
            EqualsCalls++;

            return StringComparer.OrdinalIgnoreCase.Equals(x.Kind, y.Kind) && x.Id == y.Id;
        }

        public int GetHashCode(
            ResourceKey obj
        ) => throw new InvalidOperationException("Structural validation must not hash a resource key.");
    }
}
