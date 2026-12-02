namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies cross-source node identity through native text equality, not CLR key equality.</summary>
public sealed partial class GraphNodeIndexCanonicalPopulationTests
{
    private static readonly double[] s_origin = [0];

    /// <summary>Balances native source and projection ownership after complete reads and identity rejection.</summary>
    [Theory]
    [InlineData(false, "b")]
    [InlineData(false, "a")]
    [InlineData(true, "b")]
    [InlineData(true, "a")]
    public async Task ReadAsync_CanonicalSourceOwnershipLedger_RemainsValid(
        bool database,
        string otherKey
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, otherKey, true, true, cancellationToken);
        var binding = GraphBinding.Create(fixture.Context, typeof(PopulationGraph));
        var descriptor = binding.Descriptor.NodeIndexes.Single(index => index.Name == "spatial");
        var observations = new GraphExecutionObservations();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            null,
            observations,
            cancellationToken);

        var platform = SqliteGraphReadPlatform.Instance;
        await using var session = await platform.OpenSessionAsync(binding, execution, cancellationToken);
        var count = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in GraphNodeIndexSourceReader
                .ReadAsync<string>(
                    binding,
                    GraphInstanceKey.Of(1),
                    descriptor,
                    platform,
                    session,
                    cancellationToken)

                // WHY: Source capture and demand share this same token without allocating a linked token source.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                count++;
            }
        });

        var ledger = observations.Capture();

        // Assert
        if (otherKey is "a")
        {
            Assert.Equal(
                GraphQueryFailureReason.SourceIdentityConflict,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Equal(0, count);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(2, count);
        }

        Assert.Equal(GraphObservationInvalidity.None, ledger.Invalidity);
        Assert.Equal(0, ledger.ObservedRetained);
        Assert.Equal(
            0,
            ledger.Role(GraphRetainedRole.SourceCursor)
                .Current);

        Assert.Equal(
            0,
            ledger.Role(GraphRetainedRole.ProjectionRow)
                .Current);

        Assert.Equal(ledger.Acquired, ledger.Released);
        Assert.True(
            ledger.Role(GraphRetainedRole.ProjectionRow)
                .Acquired
            > 0);
    }

    /// <summary>Normalizes returned keys in each source command without per-node identity SQL.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RefreshAsync_NativeIdentityQualification_DoesNotAddPerNodeCommands(
        bool database,
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, "b", true, true, cancellationToken);

        // WHY: Distinct native keys enlarge each real source without changing the fixed number of source cursors.
        for (var index = 0; index < 8; index++)
        {
            fixture.Context.Add(
                new FirstNode
                {
                    GraphId = 1,
                    Id = $"first-{index}",
                    X = index,
                    Rank = index,
                });

            fixture.Context.Add(
                new SecondNode
                {
                    GraphId = 1,
                    Id = $"second-{index}",
                    X = index,
                    Rank = index,
                    Member = true,
                    Indexed = true,
                });
        }

        await fixture.Context.SaveChangesAsync(cancellationToken);
        fixture.Context.ChangeTracker.Clear();
        var graph = fixture
            .Context
            .Graph<PopulationGraph>()
            .InGraph(1);

        fixture.Commands.Enabled = true;

        // Act
        long count;

        if (ordered)
        {
            using var snapshot = await graph
                .OrderedIndex<long>("ordered")
                .RefreshAsync(cancellationToken);

            count = snapshot.Count;
        }
        else
        {
            using var snapshot = await graph
                .KdIndex("spatial")
                .RefreshAsync(cancellationToken);

            count = snapshot.Count;
        }

        // Assert
        Assert.Equal(18, count);
        Assert.Equal(2, fixture.Commands.SourceReads);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Rejects distinct physical principals claiming one native NOCASE identity before publication.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task RefreshAsync_Native_EqualDifferentPrincipalsCannotPublish(
        bool database,
        bool ordered,
        bool indexed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, "a", true, indexed, cancellationToken);
        var graph = fixture
            .Context
            .Graph<PopulationGraph>()
            .InGraph(1);

        // Act
        var failure = ordered
            ? await Record.ExceptionAsync(() => graph
                .OrderedIndex<long>("ordered")
                .RefreshAsync(cancellationToken))
            : await Record.ExceptionAsync(() => graph
                .KdIndex("spatial")
                .RefreshAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SourceIdentityConflict,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>Preserves distinct native identities and excludes rows outside graph source membership.</summary>
    [Theory]
    [InlineData(false, false, "b", true, 2)]
    [InlineData(false, true, "b", true, 2)]
    [InlineData(true, false, "b", true, 2)]
    [InlineData(true, true, "b", true, 2)]
    [InlineData(false, false, "a", false, 1)]
    [InlineData(false, true, "a", false, 1)]
    [InlineData(true, false, "a", false, 1)]
    [InlineData(true, true, "a", false, 1)]
    public async Task RefreshAsync_NativeDistinctOrExcludedClaims_RemainUsable(
        bool database,
        bool ordered,
        string otherKey,
        bool member,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, otherKey, member, true, cancellationToken);
        var graph = fixture
            .Context
            .Graph<PopulationGraph>()
            .InGraph(1);

        // Act
        long count;

        if (ordered)
        {
            using var snapshot = await graph
                .OrderedIndex<long>("ordered")
                .RefreshAsync(cancellationToken);

            count = await snapshot
                .Enumerate(false)
                .CountAsync(cancellationToken);
        }
        else
        {
            using var snapshot = await graph
                .KdIndex("spatial")
                .RefreshAsync(cancellationToken);

            count = await snapshot
                .Nearest(s_origin, 10)
                .CountAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(expected, count);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }
}
