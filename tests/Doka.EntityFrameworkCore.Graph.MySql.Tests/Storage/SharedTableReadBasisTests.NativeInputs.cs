namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Native original binders retain the actual row, page and scalar-loan boundaries.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task NativeInputs_CurrentOriginalNativeInputs_RejectForeignRowsAndExpiredOwners(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            null,
            cancellationToken);

        using var current = scope.OpenSource(source);
        using var other = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine current original page is absent.");

        using var second = await other.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The independent current original page is absent.");

        var row = page[0];
        var inputs = page.NativeInputs(row);
        List<MySqlGraphParameter> parameters = [];
        var observation = frame.BeginNativeScalarObservation(cancellationToken);

        // Act
        // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreign = Record.Exception(() => page.NativeInputs(

            // WHY: Record.Exception reads the second page synchronously, before the pages and source scope are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            second[0]));

        _ = scope.Protection.BindStoredOriginalSql(page, row, parameters, observation);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var storage = MySqlGraphCommand.BindNativeParameter(command, parameters[1]);
        observation.Dispose();

        // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var staleLoan = Record.Exception(() => scope.Protection.BindStoredOriginalSql(

            // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            page,
            row,

            // WHY: Keep a fresh concrete List at this argument's evaluation point in the stale-loan probe.
            // ReSharper disable once UseCollectionExpression
            new List<MySqlGraphParameter>(),
            observation));

        // WHY: Release page before the following parent proof/frame finalization (var expired =
        // Record.Exception(inputs.RequireCurrent);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();
        var expired = Record.Exception(inputs.RequireCurrent);

        // WHY: Release second, other, current and scope before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();

        // WHY: The other owner is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        other.Dispose();

        // WHY: The current view is released before the parent proof and frame finalization, so no retained child
        // ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The scope is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(foreign);
        Assert.Equal(101L, storage.Value);
        Assert.IsType<GraphMutationRejectedException>(staleLoan);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
    }
}
