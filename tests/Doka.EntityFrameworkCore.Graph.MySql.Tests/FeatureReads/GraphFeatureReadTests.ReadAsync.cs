namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFeatureReadTests
{
    /// <summary>Preserves repeated target occurrences through the native node and window owner joins.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReadAsync_RepeatedTargetFactsAndChildren_KeepEachOriginalEdgeOrdinal(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var node = Find(request, typeof(FeatureNode));
        var window = Find(request, typeof(FeatureWindow));
        await using var edges = await source.OpenFeatureEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            static _ => [],
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        using var arcs = await edges.ReadAsync(cancellationToken);
        var originals = edges.CurrentFeatures;
        Assert.NotNull(originals);
        using var targets = features.OpenTargets(originals, node, [], "alpha", GraphTraversalDirection.Forward);
        using var targetPage = await targets.ReadAsync(128, cancellationToken);
        Assert.NotNull(targetPage);
        using var windows = features.OpenOwned(
            window,
            targetPage,
            Roles(window, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        // Act
        using var windowPage = await windows.ReadAsync(128, cancellationToken);

        // Assert
        Assert.NotNull(windowPage);
        Assert.NotNull(arcs);
        Assert.Equal(24, arcs.Count);
        Assert.Equal(24, targetPage.Count);
        Assert.All(targetPage.Rows, row => Assert.Equal("Beta", row.Key));
        Assert.Equal(Enumerable.Range(0, 24), targetPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.Equal(24, windowPage.Count);
        Assert.Equal(Enumerable.Range(0, 24), windowPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.All(windowPage.Rows, row => Assert.Equal(new DateTime(2026, 1, 1), row.Values[0]));

        // WHY: One bounded candidate read and one projection suffice for every owner on this page.
        // An individual probe per occurrence would still return all the right values and ordinals.
        var table = window.Metadata.GetTableName()!;
        Assert.InRange(
            database.Probe.Commands.Count(command => command.Sql.Contains(table, StringComparison.Ordinal)),
            1,
            2);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a dependent window read after its already-consumed owner page has been released.</summary>
    /// <param name="target">The database engine profile selected for this isolated case.</param>
    /// <param name="scoped">Whether the definition uses an explicitly mapped graph-instance key.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReadAsync_DisposedTargetPage_RejectsOwnedWindowRead(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var node = Find(request, typeof(FeatureNode));
        var window = Find(request, typeof(FeatureWindow));
        await using var edges = await source.OpenFeatureEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            static _ => [],
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        using var arcs = await edges.ReadAsync(cancellationToken);
        var originals = edges.CurrentFeatures;
        Assert.NotNull(originals);
        using var targets = features.OpenTargets(originals, node, [], "alpha", GraphTraversalDirection.Forward);
        using var targetPage = await targets.ReadAsync(128, cancellationToken);
        Assert.NotNull(targetPage);
        using var windows = features.OpenOwned(
            window,
            targetPage,
            Roles(window, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        using var windowPage = await windows.ReadAsync(128, cancellationToken);
        Assert.NotNull(windowPage);

        // Act
        // WHY: Release the target page before checking that its dependent feature-window cursor rejects further
        // reads.
        // ReSharper disable once DisposeOnUsingVariable
        targetPage.Dispose();
        var failure = await Record.ExceptionAsync(async () => await windows.ReadAsync(128, cancellationToken));

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
    }
}
