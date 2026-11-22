namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks complete durable tuple decoding shared by native and portable row readers.</summary>
public sealed class GraphAdjacencyOnlineDecodingTests
{
    /// <summary>Preserves legitimate uninitialized ownership without erasing publication coordinates.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(2UL, false)]
    public void TryObserve_AllNullOwnership_RetainsActiveAndUnfinishedPublication(
        ulong? target,
        bool coherent
    )
    {
        // Arrange
        object?[] values = [null, null, null, null, null, 1UL, target];

        // Act
        var decoded = GraphAdjacencyOnlineState.TryObserve(new Values(values), null, out var observed);

        // Assert
        Assert.True(decoded);
        Assert.Equal(1UL, observed.ActiveGeneration);
        Assert.Equal(target, observed.TargetGeneration);
        Assert.Equal(coherent, observed.IsCoherent);
        Assert.Equal(
            coherent
                ? GraphRecoveryRequirement.NotRequired
                : GraphRecoveryRequirement.Unknown,
            observed.Recovery);
    }

    /// <summary>Distinguishes an operation-specific unknown from an uninitialized lifetime.</summary>
    [Fact]
    public void TryObserve_UninitializedTuple_CannotClaimARequestedOperation()
    {
        // Arrange
        object?[] values = [null, null, null, null, null, 1UL, null];
        var operation = new GraphOnlineRebuildOperation();

        // Act
        var decoded = GraphAdjacencyOnlineState.TryObserve(new Values(values), operation, out var observed);

        // Assert
        Assert.True(decoded);
        Assert.False(observed.MatchesOperation);
        Assert.Equal(GraphRecoveryRequirement.Unknown, observed.Recovery);
    }

    /// <summary>Rejects every partial ownership tuple, including a null token beside nonnull fields.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TryObserve_PartialNullOwnership_IsMalformed(
        int missing
    )
    {
        // Arrange
        var values = Capturing();
        values[missing] = null;

        // Act
        var decoded = GraphAdjacencyOnlineState.TryObserve(new Values(values), null, out var observed);

        // Assert
        Assert.False(decoded);
        Assert.Equal(GraphRecoveryRequirement.Unknown, observed.Recovery);
    }

    /// <summary>Rejects malformed ownership scalar values before interpreting activation or recovery.</summary>
    [Theory]
    [InlineData("short-token")]
    [InlineData("generation-zero")]
    [InlineData("previous-zero")]
    [InlineData("revision-zero")]
    [InlineData("phase-unknown")]
    [InlineData("active-type")]
    [InlineData("target-type")]
    public void TryObserve_MalformedNativeScalars_CannotGrantRecoveryFacts(
        string variant
    )
    {
        // Arrange
        var values = Capturing();
        var (coordinate, invalid) = variant switch
        {
            "short-token" => (0, (object)new byte[31]),
            "generation-zero" => (1, 0UL),
            "previous-zero" => (2, 0UL),
            "revision-zero" => (4, 0UL),
            "phase-unknown" => (3, (byte)7),
            "active-type" => (5, 1L),
            "target-type" => (6, 2L),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        values[coordinate] = invalid;

        // Act
        var decoded = GraphAdjacencyOnlineState.TryObserve(new Values(values), null, out var observed);

        // Assert
        Assert.False(decoded);
        Assert.Equal(GraphRebuildActivationState.Unknown, observed.Activation);
    }

    /// <summary>Checks token and already bound generation identities while allowing initial unbound
    /// observation.</summary>
    [Theory]
    [InlineData(0UL, 0UL, true, true)]
    [InlineData(2UL, 1UL, true, true)]
    [InlineData(3UL, 1UL, true, false)]
    [InlineData(2UL, 9UL, true, false)]
    [InlineData(2UL, 1UL, false, false)]
    public void TryObserve_CompleteTuple_MatchesTheEntireRequestedIdentity(
        ulong generation,
        ulong previous,
        bool tokenMatches,
        bool expected
    )
    {
        // Arrange
        var values = Capturing();
        var token = (byte[])values[0]!;
        var operation = new GraphOnlineRebuildOperation(
            tokenMatches
                ? token
                : new byte[32])
        {
            Generation = generation,
            PreviousGeneration = previous,
        };

        // Act
        var decoded = GraphAdjacencyOnlineState.TryObserve(new Values(values), operation, out var observed);

        // Assert
        Assert.True(decoded);
        Assert.Equal(expected, observed.MatchesOperation);
        Assert.Equal(token, observed.Token);
        Assert.NotSame(token, observed.Token);
    }

    private static object?[] Capturing()
    {
        var token = new byte[32];
        token[0] = 17;

        return [token, 2UL, 1UL, (byte)GraphOnlineRebuildStage.Capturing, 1UL, 1UL, 2UL];
    }

    private readonly struct Values : IGraphAdjacencyOnlineValues
    {
        private readonly object?[] _values;

        public Values(
            object?[] values
        )
        {
            _values = values;
        }

        public object? Read(
            GraphAdjacencyOnlineCoordinate coordinate
        ) => _values[(int)coordinate];
    }
}
