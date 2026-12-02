namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMetadataOriginTests
{
    /// <summary>Exercises target catalog origin directly after genuine runtime and retained metadata reading.</summary>
    [Theory]
    [MemberData(nameof(DirectCatalogs))]
    public async Task RequirePermanentTableAsync_DirectReadOwner_RejectsSuppressedTableOrColumnCatalog(
        string target,
        string catalogKind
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

        using var synthetic = catalogKind is "table"
            ? PermanentCatalog(database.Name)
            : ColumnCatalog();

        var substitution = new DirectCatalogSubstitution(catalogKind, synthetic);
        await using var context = database.CreateContext(interceptor: substitution);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TEMPORARY TABLE `NativeGraphs` (`Id` bigint NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var actualTemporary = await ObserveTemporaryAsync(context, cancellationToken);
        await using (var guard = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            guard.Transaction = host.GetDbTransaction();
            guard.CommandText = "SELECT 1 FROM `NativeGraphs` LIMIT 0";
            await using var reader = await guard.ExecuteReaderAsync(cancellationToken);

            do
            {
                while (await reader.ReadAsync(cancellationToken)) { }
            } while (await reader.NextResultAsync(cancellationToken));
        }

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(702L)
            .Binding;

        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var nativeFacts = session.RuntimeFacts;
        using var observation = database.Probe.Observe();

        // Act
        var rejection = await Record.ExceptionAsync(async () =>
        {
            if (catalogKind is "table")
            {
                await MySqlGraphNativeTableFacts.RequirePermanentTableAsync(
                    new MySqlGraphNativeMetadataReader(session),
                    StoreObjectIdentifier.Table("NativeGraphs"),
                    cancellationToken);
            }
            else
            {
                await MySqlGraphNativeColumnFacts.ReadAsync(
                    session,
                    [new MySqlGraphNativeColumnFacts.Address(null, "NativeGraphs", "Id")],
                    cancellationToken);
            }
        });

        // Assert
        Assert.Equal(ExpectedTemporaryRows(nativeFacts), actualTemporary);
        Assert.Equal(1, substitution.Substitutions);
        Assert.True(
            Assert.IsType<DataTableReader>(substitution.Reader)
                .IsClosed);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(rejection)
                .Reason);

        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
