namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphVirtualSourceLiteralTests
{
    /// <summary>
    /// A virtual family alias must agree with native comparison in source roots and the public node query.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public async Task CompareNativeAsync_VirtualScopeAlias_UsesNativeEqualityInSourceRootsAndPublicQueries(
        string target,
        bool generated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var ordinary = database.CreateContext();
        using var compiler = generated
            ? new GraphCompilerDriver()
            : null;

        var model = compiler is not null
            ? await GenerateAsync(
                ordinary,
                compiler,
                alterManifest: null,
                operationCancellationToken: cancellationToken)
            : null;

        await using var context = database.CreateContext(model: model);
        await InitializeAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var canonical = new ScopeKey("R\u00e9sum\u00e9", 7);
        var alias = new ScopeKey("RESUME", 7);
        var unrelated = new ScopeKey("Other", 7);
        var graph = context
            .Graph<VirtualGraph>()
            .InGraph(alias);

        var instance = graph.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Instance);
        var node = graph.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        using var observation = database.Probe.Observe();
        var present = false;

        // Act
        var native = await CompareNativeAsync(context, canonical.Family, alias.Family, cancellationToken);
        var canonicalRows = await ReadRowsAsync(context, instance, canonical, cancellationToken);
        var aliasRows = await ReadRowsAsync(context, instance, alias, cancellationToken);
        var nodeRows = await ReadRowsAsync(context, node, alias, cancellationToken);
        var unrelatedRows = await ReadRowsAsync(context, instance, unrelated, cancellationToken);
        var failure = await Record.ExceptionAsync(async () =>
        {
            present = await graph.ContainsNodeAsync(11L, cancellationToken);
        });

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native.Equal);
        Assert.Equal("utf8mb4_unicode_ci", native.Collation);
        Assert.Equal(1, canonicalRows);
        Assert.Equal(1, aliasRows);
        Assert.Equal(1, nodeRows);
        Assert.Equal(0, unrelatedRows);
        Assert.Null(failure);
        Assert.True(present);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>The ordinary owner-anchored proof snapshot must keep the same virtual scope semantics.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CompareNativeAsync_ProtectedOrdinarySnapshot_AcceptsTheNativeVirtualScopeAlias(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await InitializeAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<VirtualGraph>()
            .InGraph(new ScopeKey("RESUME", 7));

        var binding = graph.Binding;
        var proof = binding.Descriptor.HostReadProofs.Single();
        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var request = new MySqlGraphHostDomainProtection.DomainRequest(
            binding,
            proof,
            GraphInstanceKey.Of(new ScopeKey("RESUME", 7)),
            [new MySqlGraphHostDomainProtection.SourceAddress(node, [7L, 11L])]);

        var participates = false;
        using var observation = database.Probe.Observe();

        // Act
        var native = await CompareNativeAsync(context, "R\u00e9sum\u00e9", "RESUME", cancellationToken);
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
                scope,
                [request],
                cancellationToken);

            participates = protection
                .Witnesses[0]
                .SnapshotParticipation[0];

            await scope.CompleteAsync(cancellationToken);
        });

        if (failure is not null)
        {
            await scope.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes scope before await transaction.RollbackAsync(cancellationToken); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
        // Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, native.Equal);
        Assert.Equal("utf8mb4_unicode_ci", native.Collation);
        Assert.Null(failure);
        Assert.True(participates);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
