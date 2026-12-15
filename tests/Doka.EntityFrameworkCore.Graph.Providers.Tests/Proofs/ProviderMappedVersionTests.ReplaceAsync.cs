namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMappedVersionTests
{
    /// <summary>A missing Host generator cannot silently preserve the instance's earlier optimistic token.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_RequiresARealSuccessorAfterAnActualGraphChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<InstanceGraph>>(options
                => new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var original = await writer.ReadVersionAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var label = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        var revision = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.NotNull(GraphFailures.Inspect(rejection));
        Assert.Equal("original", label);
        Assert.Equal(10L, revision);
        Assert.Equal(1L, original.Graph.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Verifies persisted instance successors produced by genuine native triggers.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_AcceptsAnActualNativeSuccessorAndRejectsTheOldToken(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<InstanceGraph>>(options
                => new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: false,
            changeIncarnation: false,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var original = await writer.ReadVersionAsync(cancellationToken);
        var before = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var receipt = await writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken);

        var current = await writer.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => writer
            .IfVersion(original)
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var label = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(11L, stored.Revision);
        Assert.Equal(before.Epoch, stored.Epoch);
        Assert.False(
            original
                .Export()
                .AsSpan()
                .SequenceEqual(current.Export()));

        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Equal("changed", label);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Mapped edge versions require genuine successors just like mapped instance versions.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_RejectsAChangeWithoutAHostGeneratedRevision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<OwnerGraph>>(options
                => new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal("original", stored.Label);
        Assert.Equal(7L, stored.Revision);
        Assert.Equal(11L, original.EdgeKey);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Mapped owner tokens advance only from genuine native stored successors.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_AcceptsNativeRevisionAdvancementAndPreservesIncarnation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<OwnerGraph>>(options
                => new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: true,
            changeIncarnation: false,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);
        var before = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var changed = await edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken);

        var current = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(original)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(8L, stored.Revision);
        Assert.Equal(before.Epoch, stored.Epoch);
        Assert.False(
            original
                .Export()
                .AsSpan()
                .SequenceEqual(current.Export()));

        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Equal("changed", stored.Label);
    }

    /// <summary>A revised stamp cannot authorize replacing a surviving graph instance's stable lifetime.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_RejectsAChangedIncarnationEvenWhenItsRevisionAdvances(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<InstanceGraph>>(options
                => new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: false,
            changeIncarnation: true,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var before = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var after = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Epoch, after.Epoch);
        Assert.Equal("original", stored.Label);
    }

    /// <summary>A mapped no-op requires no fabricated successor or Host revision write.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedNoop_PreservesTheRealInstanceAndOwnerStamps(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<OwnerGraph>>(options
                => new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("original"), cancellationToken);

        var current = await edge.ReadVersionAsync(cancellationToken);
        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, receipt.Outcome);
        Assert.Equal(original.Export(), current.Export());
        Assert.Equal(7L, stored.Revision);
    }

    /// <summary>A surviving mapped owner cannot exchange its incarnation while advancing a revision.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_RejectsAChangedIncarnationEvenWithANativeRevisionSuccessor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<MappedVersionContext<OwnerGraph>>(options
                => new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: true,
            changeIncarnation: false,
            cancellationToken,
            changeOwnerIncarnation: true);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var before = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var after = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Epoch, after.Epoch);
        Assert.Equal(before.Label, after.Label);
    }
}
