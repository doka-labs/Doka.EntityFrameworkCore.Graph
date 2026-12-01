namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>Rejects saved generation authority after its operation releases the owned native evidence.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Dispose_SavedGenerationAuthority_CannotOutliveItsOperation(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(
            frame,
            binding,
            s_scope,
            cancellationToken);

        var authority = protection.GenerationState;
        var generation = FixtureTarget(protection);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Dispose the protection to verify that both saved generation authority and later property access reject
        // reuse.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        var savedFailure = Record.Exception(() => authority.RequireGeneration(generation));

        // WHY: The released protection is intentionally accessed to verify its disposed-state rejection.
        // ReSharper disable once AccessToDisposedClosure
        var accessFailure = Record.Exception(() => _ = protection.GenerationState);

        // Assert
        Assert.IsType<ObjectDisposedException>(savedFailure);
        Assert.IsType<ObjectDisposedException>(accessFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
