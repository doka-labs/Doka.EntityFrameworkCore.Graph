namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    /// <summary>
    /// Advances the actual owning edge proof when the Host adds and deletes an auxiliary availability row.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task Remove_HostAuxiliary_AddDeleteUpdatesOwnerVersionWithoutReplacingTheOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = ProviderSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var oldWindow = await host.EdgeWindows.SingleAsync(cancellationToken);
        var replacement = new ProviderEdgeWindow
        {
            EdgeId = 11,
            StartUtc = epoch,
            EndUtc = epoch.AddHours(2),
        };

        // Act
        host.EdgeWindows.Remove(oldWindow);
        host.EdgeWindows.Add(replacement);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var afterAdd = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var inside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(cancellationToken);

        var outside = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddHours(3))
            .Edges
            .LongCountAsync(cancellationToken);

        host.EdgeWindows.Remove(await host.EdgeWindows.SingleAsync(cancellationToken));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var afterDelete = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var unavailable = await ProviderSeed
            .Scope(host)
            .AsOf(epoch.AddMinutes(30))
            .Edges
            .LongCountAsync(cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), afterAdd.Export());
        Assert.NotEqual(afterAdd.Export(), afterDelete.Export());
        Assert.Equal(1L, inside);
        Assert.Equal(0L, outside);
        Assert.Equal(0L, unavailable);
        Assert.Equal(11L, stored.Id);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(4L, stored.Target);
        Assert.Equal("edge-11", stored.Label);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
