namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeColumnDomainTests
{
    /// <summary>Never lets an undisposed token survive its actual range, witness or rollback lifetime.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_PrivateDomainWitness_RevokesOnItsActualOwnerLifetime(
        string target,
        string mode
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
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        var binding = GraphPrivateProofSchema.Bind(definition.Descriptor, definition.Descriptor.Sources.Single());
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            binding.Source.Metadata,
            new Dictionary<IProperty, object?> { [binding.Address[0]] = 7L },
            cancellationToken);

        using var columns = await ReadPrivateAsync(
            frame,
            definition,
            binding,
            range,
            binding.Address,
            cancellationToken);

        // Act
        if (mode is "witness")
        {
            // WHY: Columns is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            columns.Dispose();
        }
        else if (mode is "range")
        {
            // WHY: Range is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            range.Dispose();
        }
        else
        {
            await frame.CompensateAsync(
                new InvalidOperationException("actual domain witness rollback"),
                cancellationToken);
        }

        // WHY: The test intentionally submits an expired witness to verify rejection before any native dispatch.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => columns.RequireCurrent(

            // WHY: The synchronous rejection check finishes before the outer frame's final disposal.
            // ReSharper disable once AccessToDisposedClosure
            frame));

        // WHY: Columns and range is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The test releases the range at the selected transition; final cleanup then checks idempotence.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();

        if (mode is not "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
