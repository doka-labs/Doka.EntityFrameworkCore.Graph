namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCanonicalPrincipalProofTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains the genuine native-only route without requiring a Host-proof declaration or capture.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_NativeOnlyCanonicalHostPresence_NeedsNoHostProofSubcap(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, proofs: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, true, cancellationToken);
        var hostCount = await context
            .Set<Principal>()
            .CountAsync(row => row.Domain == 7 && row.Key == 2, cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(CanonicalGraph));
        var execution = Execution(binding, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var dependent = Edge(binding);
        var principal = Node(binding);
        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            null,
            cancellationToken);

        var purpose = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!);
        using var current = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var graph = maintenance.OpenSource(principal);
        using var observation = database.Probe.Observe();

        // Act
        using var page = await current.ReadAsync(2, cancellationToken);
        var count = page?.Count ?? 0;
        using var graphPage = await graph.ReadAsync(2, cancellationToken);
        var graphCount = graphPage?.Count ?? 0;

        // WHY: Release page, graphPage, current, graph and maintenance before the following parent proof/frame
        // finalization (await frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes
        // the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page?.Dispose();

        // WHY: The graph page is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        graphPage?.Dispose();

        // WHY: The current view is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The graph view is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        graph.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, hostCount); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, hostCount);
        Assert.Equal(hostCount, count);
        Assert.Equal(0, graphCount);
        Assert.Empty(binding.Descriptor.HostReadProofs);
        Assert.Null(purpose.Proof);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.CompletionValidated);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses original proof unions while preserving canonical Host visibility independently of Graph.</summary>
    [Theory]
    [MemberData(nameof(VisibilityCases))]
    public async Task ReadAsync_CanonicalHostPresence_RetainsOriginalHeadersWithoutGraphWhereSource(
        string target,
        bool visible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, visible, cancellationToken);
        var hostCount = await context
            .Set<Principal>()
            .CountAsync(row => row.Domain == 7 && row.Key == 2, cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(CanonicalGraph));
        var execution = Execution(binding, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(Requests(binding), cancellationToken);
        var original = guard
            .Observations
            .Select(item => item.Baseline)
            .ToArray();

        var dependent = Edge(binding);
        var principal = Node(binding);
        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [dependent, principal],
            guard,
            cancellationToken);

        var purpose = maintenance.CanonicalPrincipal(dependent, dependent.SourceKey!);
        var proof = purpose.Proof ?? throw new InvalidOperationException("The real Host proof is absent.");
        using var current = maintenance.OpenCanonicalPrincipal(purpose, [principal.Key!.Properties[0].Metadata]);
        using var graph = maintenance.OpenSource(principal);
        using var observation = database.Probe.Observe();

        // Act
        using var page = await current.ReadAsync(2, cancellationToken);
        var count = page?.Count ?? 0;
        using var graphPage = await graph.ReadAsync(2, cancellationToken);
        var graphCount = graphPage?.Count ?? 0;
        var headers = proof.Observations.Count;
        var retained = guard
            .Observations
            .Select(item => item.Baseline)
            .ToArray();

        // WHY: Release page, graphPage, current, graph and maintenance before the following parent proof/frame
        // finalization (guard.SealSourceBefore();); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page?.Dispose();

        // WHY: The graph page is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        graphPage?.Dispose();

        // WHY: The current view is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The graph view is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        graph.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        guard.SealSourceBefore();
        await guard.VerifyUnchangedAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);
        guard.Complete(frame);

        // WHY: The Act phase deliberately closes guard and frame before Assert.Equal( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // WHY: Act closes the frame before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            visible
                ? 1
                : 0,
            hostCount);

        Assert.Equal(hostCount, count);
        Assert.Equal(0, graphCount);
        Assert.Equal(2, headers);
        Assert.Equal(original.Length, retained.Length);

        for (var index = 0; index < original.Length; index++)
        {
            Assert.Same(original[index], retained[index]);
        }

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
