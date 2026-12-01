namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Rejects a revoked actual owner-page relation before dependent publication.</summary>
    [Theory]
    [MemberData(nameof(SourceDependencyLifetimes))]
    public async Task ReadAsync_DependentCurrentSource_RequiresTheActualOriginPageForItsEntireRead(
        string target,
        bool disposeOrigin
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
            "INSERT INTO `SourceControlInstances` (`Id`) VALUES ('ALPHA'),('BETA')",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            host,
            """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var key = source.Metadata.FindProperty(nameof(SourceControlNode.Id))!;

        // WHY: The measured nine-record origin/relation/dependent footprint now holds six text-key facts.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 15 },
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

        using var current = maintenance.OpenSource(source);
        using var origin = Assert.IsType<MySqlGraphWriteProtection.CurrentPage>(
            await current.ReadAsync(1, cancellationToken));

        await origin.EnsureNativeRelationAsync(cancellationToken);
        var relation = origin.NativeRelation;
        var row = Expression.Parameter(source.Metadata.ClrType, "dependent");
        var parent = Expression.Parameter(source.Metadata.ClrType, "origin");
        var equal = GraphRelationalProjection.Equal(
            GraphRelationalProjection.Property(row, key),
            GraphRelationalProjection.Property(parent, key));

        var participation = Expression.Lambda(
            MySqlGraphSourceQuery.Any(
                relation.Query,
                Expression.Lambda(equal, parent)),
            row);

        using var dependent = maintenance.OpenFeatureSource(
            source,
            MySqlGraphWriteProtection.MaintenanceScope.RequiredProperties(source),
            participation,
            MySqlGraphNativeReadDependency.FromPoints(relation));

        if (disposeOrigin)
        {
            // WHY: The disposeOrigin theory branch intentionally revokes the originating scope before testing its
            // dependent replay.
            // ReSharper disable once DisposeOnUsingVariable
            origin.Dispose();
        }

        List<long> ids = [];

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var page = await dependent.ReadAsync(1, cancellationToken);

            if (page is not null)
            {
                for (var index = 0; index < page.Count; index++)
                {
                    ids.Add((long)page.Root.Value(page[index], key)!);
                }
            }
        });

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        dependent.Dispose();

        // WHY: The origin view is released before the frame is compensated or completed and ownership is inspected.
        // ReSharper disable once DisposeOnUsingVariable
        origin.Dispose();

        // WHY: The current view is released before the frame is compensated or completed and ownership is inspected.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The maintenance view is released before the frame is compensated or completed and ownership is
        // inspected.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(
            failure ?? new IOException("The dependent source control completed."),
            CancellationToken.None);

        // Assert
        if (disposeOrigin)
        {
            Assert.IsType<ObjectDisposedException>(failure);
            Assert.Empty(ids);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(s_expectedLong1L, ids);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Replays an auxiliary source's actual graph scope after its input converter changes.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ReadAsync_AuxiliaryCurrentSource_ReplaysItsActualProtectedMappedGraphScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new SourceScopeCodec();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, codec, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var key = source.Metadata.FindProperty(nameof(SourceControlWindow.StorageId))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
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
            "LOGICAL",
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        var capturedCalls = codec.Calls;
        codec.NativeScope = "BETA";
        using var features = new MySqlGraphFeatureSource(maintenance);
        using var current = features.Open(source);
        List<long> ids = [];

        // Act
        while (true)
        {
            using var page = await current.ReadAsync(1, cancellationToken);

            if (page is null)
            {
                break;
            }

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], key)!);
            }
        }

        var conversions = codec.Calls - capturedCalls;

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The feature view is released before the frame is compensated or completed and ownership is inspected.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // WHY: The maintenance view is released before the frame is compensated or completed and ownership is
        // inspected.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();
        await frame.CompensateAsync(new IOException("The auxiliary replay control completed."), CancellationToken.None);

        // Assert
        Assert.Equal(s_expectedLong11L, ids);
        Assert.Equal(0, conversions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
