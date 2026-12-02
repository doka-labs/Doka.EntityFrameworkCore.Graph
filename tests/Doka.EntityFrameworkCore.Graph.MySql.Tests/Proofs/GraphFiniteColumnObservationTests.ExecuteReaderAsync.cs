namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFiniteColumnObservationTests
{
    /// <summary>Qualifies native protection with ordinary SELECT and no additional SHOW requirement.</summary>
    [Theory]
    [MemberData(nameof(SelectGrantCases))]
    public async Task ExecuteReaderAsync_ActualTableQualification_PreservesTableAndColumnOnlySELECTGrants(
        string target,
        bool columnOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owned = await CreateAsync(target, "enum", false, null, cancellationToken);
        await using var account = await SelectAccount.CreateAsync(owned, columnOnly, cancellationToken);
        await using var context = owned.Database.CreateContext();
        context.Database.SetConnectionString(account.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var show = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        show.Transaction = host.GetDbTransaction();
        show.CommandText = "SHOW CREATE TABLE `NativeGraphs`";
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var boundary = new MySqlGraphMutationBoundary();
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var table = new MySqlGraphMutationTable(
            context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual mapped instance table is absent."),
            context.GetService<ISqlGenerationHelper>());

        using var observation = owned.Database.Probe.Observe();

        // Act
        var denied = await Record.ExceptionAsync(async () =>
        {
            await using var reader = await show.ExecuteReaderAsync(cancellationToken);

            do
            {
                while (await reader.ReadAsync(cancellationToken)) { }
            } while (await reader.NextResultAsync(cancellationToken));
        });

        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ConsumeProtectionAsync(scope, table, cancellationToken);
        await MySqlGraphNativeTableFacts.RequireProtectedInnoDbTableAsync(scope, table, cancellationToken);
        var commands = owned.Database.Probe.Commands.ToArray();
        await scope.CompleteAsync(cancellationToken);

        // Assert
        if (columnOnly)
        {
            Assert.Contains(
                Assert.IsType<MySqlException>(denied)
                    .Number,
                s_expectedInt11421143);
        }
        else
        {
            Assert.Null(denied);
        }

        Assert.True(boundary.MarkerCreated);
        Assert.Single(commands, IsActualTableCatalog);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("SHOW CREATE ", StringComparison.Ordinal));
        Assert.Equal(0, owned.Database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
