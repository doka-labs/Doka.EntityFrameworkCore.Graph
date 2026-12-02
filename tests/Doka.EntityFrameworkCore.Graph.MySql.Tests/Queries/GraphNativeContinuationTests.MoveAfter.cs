namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    /// <summary>Checks that denied replacement leaves the real old position and native continuation intact.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MoveAfter_PositionReplacement_ReservesTheNewCopyBeforeReleasingItsExistingNativeBound(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<SeekGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var edge = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var address = MySqlGraphAddressQuery.Bind(session, edge)
            ?? throw new InvalidOperationException("The literal native composite address must qualify for seek.");

        address.MoveAfter(0, new object?[] { 7L, "Z", 1L });
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Record.Exception completes this position check before the address owner is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => address.MoveAfter(0, new object?[] { 7L, "Z", 2L }));
        var heldAfterDenial = execution.RetainedRecords;
        var ordinary = MySqlGraphSourceQuery.Root(context, edge, GraphInstanceKey.Of(7L));
        var bounded = address.Direct(ordinary);
        var typed = bounded.Provider.CreateQuery<SeekEdge>(bounded.Expression);
        var remaining = await typed
            .Where(row => row.From == 1)
            .OrderBy(row => row.Order)
            .Select(row => row.Order)
            .ToArrayAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // WHY: Release the denied continuation address before checking the retained-state ledger returns to zero.
        // ReSharper disable once DisposeOnUsingVariable
        address.Dispose();

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(1, heldAfterDenial);
        Assert.Equal(new long[] { 2, 3 }, remaining);
        Assert.Contains(
            commands,
            command => command.Parameters.Any(parameter =>
                parameter.Name.TrimStart('@') == "seek_l2" && Equals(parameter.Value, 1L)));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
