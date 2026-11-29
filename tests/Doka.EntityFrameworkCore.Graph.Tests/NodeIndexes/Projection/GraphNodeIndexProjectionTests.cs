namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies bounded current Host resolution through public index APIs and actual SQLite readers.</summary>
public sealed partial class GraphNodeIndexProjectionTests
{
    private static readonly double[] s_origin = [0];
    private static readonly double[] s_upper = [65];

    /// <summary>Resolves current payload, missing nodes and null values without losing captured ranks.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollectAsync_OrderedResolution_UsesCurrentHostDataWithoutDroppingCapturedReferences(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        await fixture.ChangeHostAsync(cancellationToken);
        var query = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name);

        // Act
        var rows = await CollectAsync(query, cancellationToken);

        // Assert
        Assert.Equal(65, rows.Count);
        Assert.Equal("updated", rows[0].Current.Value);
        Assert.True(rows[1].Current.IsSpecified);
        Assert.Null(rows[1].Current.Value);
        Assert.False(rows[2].Current.IsSpecified);
        Assert.False(rows[3].Current.IsSpecified);
        Assert.True(rows[4].Current.IsSpecified);
        Assert.Equal(5, rows[4].IndexValue.SortKey);
        Assert.False(rows[5].Current.IsSpecified);
        Assert.InRange(fixture.Guard.HostBatches, 1, 3);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Spatial queries close every index cursor before issuing current Host projection SQL.</summary>
    [Theory]
    [InlineData(false, "nearest")]
    [InlineData(false, "radius")]
    [InlineData(false, "box")]
    [InlineData(true, "nearest")]
    [InlineData(true, "radius")]
    [InlineData(true, "box")]
    public async Task CollectAsync_SpatialResolution_PreservesTheSelectedQueryAndReaderOwnership(
        bool database,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        await fixture.ChangeHostAsync(cancellationToken);
        var source = operation switch
        {
            "nearest" => fixture.Spatial.Nearest(s_origin, 3),
            "radius" => fixture.Spatial.WithinRadius(s_origin, 65),
            "box" => fixture.Spatial.WithinRange(s_origin, s_upper),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        // Act
        var rows = await CollectAsync(source.ResolveCurrent<Node, string?>(static row => row.Name), cancellationToken);

        // Assert
        Assert.Equal(
            operation is "nearest"
                ? 3
                : 65,
            rows.Count);

        Assert.Equal("updated", rows[0].Current.Value);
        Assert.True(rows[1].Current.IsSpecified);
        Assert.Null(rows[1].Current.Value);
        Assert.False(rows[2].Current.IsSpecified);
        Assert.InRange(
            fixture.Guard.HostBatches,
            1,
            operation is "nearest"
                ? 1
                : 3);

        Assert.Equal(1, rows[0].IndexValue.Node.Key);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }

    /// <summary>Requested entities remain detached and do not reuse unsaved tracked Host state.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollectAsync_HostEntities_AreExplicitlyResolvedWithoutTrackingOrSaving(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        await fixture.ChangeHostAsync(cancellationToken);
        var tracked = new Node
        {
            GraphId = 1,
            Id = 1,
            Name = "unsaved",
            Rank = 1,
            IsVisible = true,
        };

        fixture
            .Context
            .Attach(tracked)
            .Property(row => row.Name)
            .IsModified = true;

        // Act
        var rows = await CollectAsync(
            fixture
                .Ordered
                .Find(1)
                .ResolveCurrent<Node>(),
            cancellationToken);

        // Assert
        var row = Assert.Single(rows);
        Assert.Equal("updated", row.Current.Value.Name);
        Assert.NotSame(tracked, row.Current.Value);
        Assert.Same(
            tracked,
            Assert.Single(fixture.Context.ChangeTracker.Entries())
                .Entity);

        Assert.Equal(
            EntityState.Modified,
            fixture.Context.Entry(tracked)
                .State);

        Assert.Equal(1, fixture.Guard.HostBatches);
    }

    /// <summary>Nested explicit resolutions retain the original node identity and close intermediate readers.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CollectAsync_ChainedExplicitProjections_PreservePresenceAndCapturedIndexValues(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        await fixture.ChangeHostAsync(cancellationToken);
        var query = fixture
            .Ordered
            .Find(5)
            .ResolveCurrent<Node, string?>(static row => row.Name)
            .ResolveCurrent<Node, long>(static row => row.Rank);

        // Act
        var rows = await CollectAsync(query, cancellationToken);

        // Assert
        var row = Assert.Single(rows);
        Assert.Equal(-1, row.Current.Value);
        Assert.Equal("name5", row.IndexValue.Current.Value);
        Assert.Equal(5, row.IndexValue.IndexValue.SortKey);
        Assert.InRange(fixture.Guard.HostBatches, 1, 2);
    }

    /// <summary>Cancellation releases both the shared native session and every deferred reader.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsyncEnumerator_CancellationDuringConsumption_AllowsTheSameQueryToRunAgain(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        var query = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name);

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bool advanced;
        Exception? failure;

        // Act
        await using (var reader = query
            .ReadAsync(canceled.Token)
            .GetAsyncEnumerator(canceled.Token))
        {
            advanced = await reader.MoveNextAsync();
            await canceled.CancelAsync();
            failure = await Record.ExceptionAsync(async () => await reader.MoveNextAsync());
        }

        var count = await query.CountAsync(cancellationToken);

        // Assert
        Assert.True(advanced);
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(65, count);
    }

    /// <summary>Equivalent independent projections share page positions; a changed projection is rejected.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportPosition_ProjectionPositions_AreSemanticRatherThanBoundToOneDescription(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        var first = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name);

        var page = await first.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);
        var encoded = Assert
            .IsType<GraphPagePosition>(page.After)
            .Export();

        var second = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name);

        var changed = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name + "!");

        // Act
        var position = second.ImportPosition(encoded);
        var next = await second.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 2),
            cancellationToken);

        var failure = Record.Exception(() => changed.ImportPosition(encoded));

        // Assert
        Assert.Equal([3, 4], next.Items.Select(static row => row.IndexValue.Reference.Key));
        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>Real EF projection and cursor-cleanup failures remain visible in their original order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CountAsync_ProjectionAndNativeCursorFailureBoth_SurviveCleanup(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(database, cancellationToken);
        var cleanup = new IOException("Current Host cursor cleanup failed.");
        fixture.Guard.CurrentReaderCleanupFailure = cleanup;
        var query = fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string>(static row => ThrowCurrent(row.Id));

        // Act
        var failure = await Record.ExceptionAsync(async () => await query.CountAsync(cancellationToken));
        fixture.Guard.Reset();
        var count = await fixture
            .Ordered
            .Enumerate(false)
            .ResolveCurrent<Node, string?>(static row => row.Name)
            .CountAsync(cancellationToken);

        // Assert
        var errors = Assert
            .IsType<AggregateException>(failure)
            .Flatten()
            .InnerExceptions;

        Assert.Equal(
            "Current projection failed.",
            Assert.IsType<InvalidOperationException>(errors[0])
                .Message);

        Assert.Contains(errors, error => ReferenceEquals(error, cleanup));
        Assert.Equal(65, count);
    }

    private static string ThrowCurrent(
        long node
    ) => throw new InvalidOperationException(
        node > 0
            ? "Current projection failed."
            : "Unexpected input.");

    private static async Task<List<T>> CollectAsync<T>(
        GraphNodeIndexQuery<T> query,
        CancellationToken cancellationToken
    )
    {
        var rows = new List<T>();

        // WHY: Preserve explicit demand cancellation although ReadAsync already captures this same token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            rows.Add(row);
        }

        return rows;
    }
}
