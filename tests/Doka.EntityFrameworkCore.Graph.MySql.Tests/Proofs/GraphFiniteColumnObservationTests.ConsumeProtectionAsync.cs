namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    /// <summary>Reuses one actual table qualification and revokes its facts at compensation and scope close.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ConsumeProtectionAsync_RepeatedProtectedTableQualification_IsScopedAndRevokedByCompensation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var table = new MySqlGraphMutationTable(
            context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual mapped instance table is absent."),
            context.GetService<ISqlGenerationHelper>());

        var primary = new InvalidOperationException("End the qualified table scope through actual compensation.");
        using var observation = database.Probe.Observe();

        // Act
        await ConsumeProtectionAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        var before = database.Probe.Commands.Count(IsActualTableCatalog);
        await scope.CompensateAsync(primary, cancellationToken);
        var compensated = await Record.ExceptionAsync(async () =>
            await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken));

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (var closed = await Record.ExceptionAsync(async () =>); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var closed = await Record.ExceptionAsync(async () =>
            await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken));

        var after = database.Probe.Commands.Count(IsActualTableCatalog);

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(before, after);
        Assert.NotNull(compensated);
        Assert.NotNull(closed);
        Assert.True(boundary.MarkerCreated);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
