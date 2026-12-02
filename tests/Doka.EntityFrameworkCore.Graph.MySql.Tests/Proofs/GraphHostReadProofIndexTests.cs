namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies installed native dependency indexes through the actual mapped physical guard.</summary>
public sealed class GraphHostReadProofIndexTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostReadProofIndexTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses each selected MariaDB engine and both independently declared dependency domains.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var targets = MariaDbTarget
                .Selected()
                .ToArray();

            var cases = new TheoryData<string, bool>();

            foreach (var targetValue in targets)
            {
                cases.Add(targetValue.Alias, false);
                cases.Add(targetValue.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Creates a real domain path through Graph conventions and qualifies an empty locked range.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task DrainAsync_InstalledDependencyPrefix_IsUsableByTheActualNativeGuard(
        string target,
        bool second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphHostNoOpTestModel.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(
            context,
            second
                ? typeof(GraphHostNoOpTestModel.GraphB)
                : typeof(GraphHostNoOpTestModel.GraphA));

        var proof = binding.Descriptor.HostReadProofs.Single();
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        // WHY: Range borrowing requires this exact fixture binding in the frame's finite envelope.
        scope.BindHostDefinitions([binding]);
        var storage = MySqlGraphHostProofStore.Bind(binding, proof, GraphInstanceKey.Of(7L));
        var range = storage.Ranges.Single(item => item.Table.Metadata == proof.Dependencies[0].Metadata);
        var tableName = second
            ? "HostNoOpRulesB"
            : "HostNoOpRulesA";

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await range.DrainAsync(scope, cancellationToken));
        var indexes = await ReadIndexesAsync(context, tableName, cancellationToken);

        if (failure is null)
        {
            await scope.CompleteAsync(cancellationToken);
        }
        else
        {
            await scope.CompensateAsync(failure, cancellationToken);
        }

        var openReaders = database.Probe.OpenReaders;

        // Assert
        Assert.Null(failure);
        Assert.Contains(
            indexes,
            index => index is { Column: "GraphId", Position: 1, Unique: false, Type: "BTREE", Prefix: null });

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("FORCE INDEX", StringComparison.Ordinal)
                && command.Sql.Contains($$"""`{{tableName}}`""", StringComparison.Ordinal)
                && command.Sql.EndsWith("FOR UPDATE", StringComparison.Ordinal));

        Assert.Equal(0, openReaders);
    }

    private static async Task<List<IndexColumn>> ReadIndexesAsync(
        DbContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
        SELECT COLUMN_NAME, SEQ_IN_INDEX, NON_UNIQUE, INDEX_TYPE, SUB_PART
        FROM information_schema.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<IndexColumn> result = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(
                new IndexColumn(
                    reader.GetString(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2) == 0,
                    reader.GetString(3),
                    reader.IsDBNull(4)
                        ? null
                        : reader.GetInt32(4)));
        }

        return result;
    }

    private sealed record IndexColumn(
        string Column,
        int Position,
        bool Unique,
        string Type,
        int? Prefix
    );
}
