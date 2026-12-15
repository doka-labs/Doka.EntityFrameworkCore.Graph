namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects replay transport through another mapping before native dispatch.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task MatchMappedAsync_CapturedSourceScope_ReplayRequiresTheExactOriginalMapping(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA')",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            "ALPHA",
            cancellationToken);

        var table = new MySqlGraphMutationTable(source.Metadata, host.GetService<ISqlGenerationHelper>());
        var scope = source.Metadata.FindProperty(nameof(SourceControlNode.Tenant))!;
        var mapping = scope.GetRelationalTypeMapping();
        var clone = mapping.Clone(mappingInfo: null, providerValueComparer: mapping.ProviderValueComparer)
            ?? throw new InvalidOperationException("The replay control has no cloned native mapping.");

        var prefix = maintenance.Protection.TryRequireSourceScope(source)
            ?? throw new InvalidOperationException("The replay control has no acquired source scope.");

        var captured = prefix
            .BindValues(frame, table)[scope];

        using var observation = database.Probe.Observe();
        var commands = database.Probe.Commands.Count;

        // Act
        var wrongMapping = await Record.ExceptionAsync(async () =>
        {
            _ = await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
                frame,
                clone,
                null,
                captured,
                "ALPHA",
                cancellationToken);
        });

        var wrongProperty = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                source.Metadata,
                new Dictionary<IProperty, object?>
                {
                    [source.Metadata.FindProperty(nameof(SourceControlNode.Id))!] = captured,
                },
                cancellationToken);
        });

        var afterRejected = database.Probe.Commands.Count;
        var accepted = await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
            frame,
            mapping,
            null,
            captured,
            "ALPHA",
            cancellationToken);

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("End the native replay mapping control."), CancellationToken.None);

        // Assert
        Assert.NotSame(mapping, clone);
        Assert.Equal(mapping.StoreType, clone.StoreType);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongMapping)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(wrongProperty)
                .Reason);

        Assert.DoesNotContain(
            database
                .Probe
                .Commands
                .Skip(commands)
                .Take(afterRejected - commands),
            command => command.Sql.Contains($$"""FROM {{table.Address}}""", StringComparison.Ordinal));

        Assert.True(accepted);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>A returned EF wrapper cannot turn unequal native structural coordinates into permission.</summary>
    [Theory]
    [MemberData(nameof(SyntheticLiteralResults))]
    public async Task MatchMappedAsync_NativeLiteralEquality_IgnoresASyntheticTrueWrapper(
        string target,
        bool mapped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var replacement = new SyntheticLiteralResult();
        await using var context = database.CreateContext(interceptor: replacement);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<LiteralGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var node = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding.HostBinding,
            execution,
            boundary,
            cancellationToken);

        // Act
        var equal = mapped
            ? await MySqlGraphNativeLiteralEquality.MatchMappedAsync(
                frame,
                node.Metadata.FindProperty(nameof(MaintenanceFixture.Node.Id))!.GetRelationalTypeMapping(),
                "utf8mb4_unicode_ci",
                "first",
                "second",
                cancellationToken)
            : await MySqlGraphNativeLiteralEquality.MatchAsync(
                frame,
                node.Key!,
                GraphSourceKey.Of(new LiteralNodeKey(4, "first")),
                cancellationToken);

        var nativeFalse = await MaintenanceFixture.ScalarAsync(context, "SELECT 3 <=> 4", cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.False(equal);
        Assert.Equal(0L, nativeFalse);
        Assert.NotNull(replacement.Reader);
        Assert.True(replacement.Reader.InnerDisposed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
