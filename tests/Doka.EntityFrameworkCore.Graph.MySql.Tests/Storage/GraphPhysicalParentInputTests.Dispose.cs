namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPhysicalParentInputTests
{
    /// <summary>Revokes copied dependencies and original operands when any genuine borrowed owner ends.</summary>
    [Theory]
    [MemberData(nameof(LifetimeCases))]
    public async Task Dispose_PhysicalParentInputs_EndWithTheirOriginalOwner(
        string target,
        string owner
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new LocatorCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var parent = Parent(binding);
        var scope = parent.Metadata.FindProperty(nameof(NativeEdge.GraphId))!;
        using var observation = database.Probe.Observe();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            parent.Metadata,
            new Dictionary<IProperty, object?> { [scope] = 702L },
            cancellationToken);

        using var cursor = range.OpenCursor([]);
        using var page = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The actual native parent row is absent.");

        var inputs = MySqlGraphNativeReadDependency.ObservePhysicalParentRow(frame, binding, parent, page, 0);
        var dependency = inputs.Dependency;
        var copy = dependency;
        var operand = inputs.Operand(0);

        // Act
        switch (owner)
        {
            case "page":
                // WHY: This explicit page.Dispose call is the lifecycle action whose completion/failure or immediate
                // rejection is observed; lexical cleanup cannot replace that timed test action.
                // ReSharper disable once DisposeOnUsingVariable
                page.Dispose();

                break;
            case "range":
                // WHY: This explicit range.Dispose call is the lifecycle action whose completion/failure or immediate
                // rejection is observed; lexical cleanup cannot replace that timed test action.
                // ReSharper disable once DisposeOnUsingVariable
                range.Dispose();

                break;
            case "frame":
                // WHY: Frame is explicitly released at the selected test transition and again on the final
                // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using
                // owner.
                // ReSharper disable once DisposeOnUsingVariable
                await frame.DisposeAsync();

                break;
            default:
                throw new InvalidOperationException("The original borrowed owner is absent.");
        }

        Assert.ThrowsAny<InvalidOperationException>(inputs.RequireCurrent);

        // WHY: A bound method group copies this value-type receiver; the lambda preserves its variable access.
        // ReSharper disable once ConvertClosureToMethodGroup
        Assert.ThrowsAny<InvalidOperationException>(() => copy.RequireCurrent());
        Assert.ThrowsAny<InvalidOperationException>(() => operand.Parameter(operand.Property, "revoked"));

        // WHY: Page is explicitly released at the selected test transition and again on the final cleanup/idempotence
        // path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Release cursor before the following parent proof/frame finalization (range.Dispose();); otherwise
        // retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        cursor.Dispose();

        // WHY: Range is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();

        if (owner != "frame")
        {
            await frame.CompleteAsync(cancellationToken);

            // WHY: Frame is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
        }

        // Assert
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.True(boundary.GatesReleased);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
