namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    /// <summary>Detects delete/recreate incarnation changes even when the logical key and data are identical.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(
        nameof(ProviderSuppliedIdentityTests.SuppliedKeyTargets),
        MemberType = typeof(ProviderSuppliedIdentityTests))]
    public async Task RemoveAsync_PrivateIncarnations_PreventAbaConditionalWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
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

        // Act
        await writer
            .Edge(11L)
            .RemoveAsync(cancellationToken);

        await writer.AddNamedEdgeAsync(11L, new EdgeInput<long>(1, 4), cancellationToken);
        var after = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var rejected = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(before)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(rejected);
        Assert.Equal(11L, stored.Id);
        Assert.Equal("edge", stored.Label);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
