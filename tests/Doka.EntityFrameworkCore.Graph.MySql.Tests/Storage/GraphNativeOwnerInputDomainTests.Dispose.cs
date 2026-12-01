namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeOwnerInputDomainTests
{
    /// <summary>Requires the actual source facts, table and input lifetime after successful qualification.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_ComparisonDomain_RespectsForeignOrRevokedOwnersAndActualWorkspaceDependence(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        using var domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
            frame,
            binding,
            input,
            columns,
            workspace,
            "lifetime",
            cancellationToken);

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherBinding = GraphBinding.Create(otherContext, typeof(InputDomainGraph));
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        // Act
        if (mode == "input")
        {
            // WHY: Input is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            input.Dispose();
        }

        if (mode == "columns")
        {
            // WHY: Columns is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            columns.Dispose();
        }

        if (mode == "workspace")
        {
            await workspace.CleanupAsync(cancellationToken);
        }

        if (mode == "domain")
        {
            // WHY: Domain is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            domain.Dispose();
        }

        if (mode == "rollback")
        {
            await workspace.CleanupAsync(cancellationToken);
            await frame.CompensateAsync(
                new InvalidOperationException("Controlled comparison completion."),
                cancellationToken);
        }

        MySqlGraphNativeColumnFacts.ComparisonRoute? actualRoute = null;
        var failure = Record.Exception(() =>
        {
            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            domain.RequireCurrent(
                mode == "frame"

                    // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    ? otherFrame

                    // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership
                    // witness.
                    // ReSharper disable once AccessToDisposedClosure
                    : frame,
                mode == "binding"
                    ? otherBinding
                    : binding,
                source,
                role);

            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            _ = domain.Parameter(

                // WHY: This immediate rejection check intentionally submits the expired or foreign input witness.
                // ReSharper disable once AccessToDisposedClosure
                input,
                "value");

            // WHY: This synchronous rejection probe intentionally submits the disposed or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            actualRoute = domain.Route(

                // WHY: Record.Exception completes this route check before the outer input owner is disposed.
                // ReSharper disable once AccessToDisposedClosure
                input);
        });

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Domain, input and columns is explicitly released at the selected test transition and again on the
        // final cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        domain.Dispose();

        // WHY: The test releases the input at the selected transition; final cleanup then checks idempotence.
        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // WHY: The test releases the columns at the selected transition; final cleanup then checks idempotence.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (if (mode != "rollback"));
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (mode != "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        if (mode == "workspace"
            && !database.Target.IsMariaDb)
        {
            // WHY: Original-parameter comparison owns no scratch table and survives unrelated workspace cleanup.
            Assert.Null(failure);
            Assert.Equal(MySqlGraphNativeColumnFacts.ComparisonRoute.OriginalParameter, actualRoute);
            Assert.Null(domain.Table);
        }
        else
        {
            Assert.NotNull(failure);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
