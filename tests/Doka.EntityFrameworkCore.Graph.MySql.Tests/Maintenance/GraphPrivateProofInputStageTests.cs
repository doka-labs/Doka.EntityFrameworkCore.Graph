namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Probes lossless comparison inputs independently of private proof or participation authority.</summary>
public sealed class GraphPrivateProofInputStageTests
{
    private static readonly long[] s_expectedLong0L1L2L = [0L, 1L, 2L];
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofInputStageTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses the same real width and scale mappings as the accepted endpoint comparison oracle.</summary>
    public static TheoryData<string, string> Cases => GraphPrivateProofEndpointDomainTests.Cases;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps duplicate parent inputs while deduplicating only the resulting complete child identity.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReadPairsAsync_WideComparisonInputs_PreserveValuesAndDriveIndexedChildProbes(
        string target,
        string domain
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var text = domain == "varchar";
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            text
                ? GraphPrivateProofEndpointDomainTests.ConfigureString
                : GraphPrivateProofEndpointDomainTests.ConfigureDecimal,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var graph = text
            ? typeof(GraphPrivateProofEndpointDomainTests.StringGraph)
            : typeof(GraphPrivateProofEndpointDomainTests.DecimalGraph);

        var definition = GraphBinding.Create(context, graph)
            .Descriptor;

        var source = definition.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        Assert.Empty(source.Metadata.GetForeignKeys());
        var from = source.SourceKey!.Components.Single()
            .Property!.Metadata;

        var to = source.TargetKey!.Components.Single()
            .Property!.Metadata;

        var locator = Assert.Single(source.Metadata.FindPrimaryKey()!.Properties);
        var table = new MySqlGraphMutationTable(source.Metadata, context.GetService<ISqlGenerationHelper>());
        var index = source
                .Metadata
                .GetIndexes()
                .Where(candidate => ReferenceEquals(candidate.Properties[0], from))
                .MinBy(candidate => candidate.Properties.Count)
            ?? throw new InvalidOperationException("The actual child source has no leading owner index.");

        var helper = context.GetService<ISqlGenerationHelper>();
        var address = helper.DelimitIdentifier("proof_input_stage");
        var sequence = helper.DelimitIdentifier("Sequence");
        var input = helper.DelimitIdentifier("Input");
        var insertInput = $$"""INSERT INTO {{address}} ({{sequence}},{{input}}) VALUES (@sequence,@input)""";
        object wide = text
            ? new string('x', 40)
            : 1.123m;

        object control = text
            ? new string('x', 32)
            : 1.12m;

        var native = MySqlGraphWorksetModelPolicy.Native(source.SourceKey.Components.Single());
        var domainSql = text
            ? $$"""
            LONGTEXT COLLATE {{
                helper.DelimitIdentifier(
                    native.Collation
                    ?? throw new InvalidOperationException("The actual string fixture has no declared collation."))
            }}
            """
            : "DECIMAL(65,30)";

        await ExecuteAsync(
            context,
            $$"""
            INSERT INTO {{table.Address}} ({{table.Column(locator)}},{{table.Column(from)}},
            {{table.Column(to)}}) VALUES (1,@value,@value)
            """,
            [new MySqlGraphParameter("value", from.GetRelationalTypeMapping(), control, false)],
            cancellationToken);

        var created = false;

        try
        {
            await ExecuteAsync(
                context,
                $$"""
                CREATE TEMPORARY TABLE {{address}} ({{sequence}} BIGINT NOT NULL PRIMARY KEY,{{input}}
                {{domainSql}} NOT NULL) ENGINE=InnoDB
                """,
                null,
                cancellationToken);

            created = true;
            await InsertInputAsync(
                context,
                insertInput,
                locator,
                to,
                0,
                wide,
                cancellationToken);

            await InsertInputAsync(
                context,
                insertInput,
                locator,
                to,
                1,
                control,
                cancellationToken);

            await InsertInputAsync(
                context,
                insertInput,
                locator,
                to,
                2,
                control,
                cancellationToken);

            var warnings = await MaintenanceFixture.ScalarAsync(context, "SHOW COUNT(*) WARNINGS", cancellationToken);
            Assert.Equal(0L, warnings);
            var join = $$"""
                {{address}} AS i STRAIGHT_JOIN {{table.Address}} AS c FORCE INDEX
                ({{helper.DelimitIdentifier(index.GetDatabaseName()!)}}) ON c.{{table.Column(from)}}=i.{{input}}
                """;

            var identity = $$"""c.{{table.Column(locator)}}""";

            // Act
            var matchingInputs = await ReadPairsAsync(
                context,
                $$"""SELECT i.{{sequence}},{{identity}} FROM {{join}} ORDER BY i.{{sequence}}""",
                cancellationToken);

            var childCount = await MaintenanceFixture.ScalarAsync(
                context,
                $$"""SELECT COUNT(*) FROM (SELECT DISTINCT {{identity}} FROM {{join}}) AS admitted""",
                cancellationToken);

            var echo = await ReadInputsAsync(
                context,
                $$"""
                SELECT {{sequence}},{{
                    (text
                        ? $$"""HEX({{input}})"""
                        : $$"""CAST({{input}} AS CHAR)""")
                }} FROM {{address}} ORDER BY {{sequence}}
                """,
                cancellationToken);

            var plan = await ReadPlanAsync(
                context,
                $$"""{{MySqlExplainFacts.TraditionalPrefix(context)}}SELECT DISTINCT {{identity}} FROM {{join}}""",
                cancellationToken);

            // Assert
            Assert.Equal(new[] { (1L, 1L), (2L, 1L) }, matchingInputs);
            Assert.Equal(1L, childCount);
            Assert.Equal(s_expectedLong0L1L2L, echo.Select(row => row.Sequence));
            Assert.Equal(
                text
                    ? Convert.ToHexString(Encoding.UTF8.GetBytes((string)wide))
                    : "1.123000000000000000000000000000",
                echo[0].Value);

            Assert.Equal(
                text
                    ? Convert.ToHexString(Encoding.UTF8.GetBytes((string)control))
                    : "1.120000000000000000000000000000",
                echo[1].Value);

            Assert.Equal(echo[1].Value, echo[2].Value);
            var childPlan = Assert.Single(plan, row => row.Table == "c");
            Assert.True(
                childPlan.Key == index.GetDatabaseName() && childPlan.Access is "ref" or "eq_ref",
                JsonSerializer.Serialize(
                    new
                    {
                        domain,
                        plan,
                        matchingInputs,
                        childCount,
                        echo,
                    }));

            Assert.Empty(context.ChangeTracker.Entries());
            Assert.Equal(0, database.Probe.OpenReaders);
            Assert.Equal(0, database.Probe.HostConstructions);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        finally
        {
            if (created)
            {
                await ExecuteAsync(context, $$"""DROP TEMPORARY TABLE {{address}}""", null, CancellationToken.None);
            }
        }
    }

    private static async Task InsertInputAsync(
        NativeContext context,
        string insertSql,
        IProperty locator,
        IProperty to,
        long ordinal,
        object value,
        CancellationToken cancellationToken
    )
    {
        await using var bindingCommand = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var mapping = to.GetRelationalTypeMapping();
        var bound = Assert.IsType<MySqlParameter>(
            MySqlGraphCommand.BindNativeParameter(
                bindingCommand,
                new MySqlGraphParameter("input", mapping, value, false)));

        var recipe = MySqlGraphNativeParameter
            .CaptureNative(bound)
            .RetainInputValue();

        await ExecuteAsync(
            context,
            insertSql,
            [
                new MySqlGraphParameter("sequence", locator.GetRelationalTypeMapping(), checked((int)ordinal), false),
                new MySqlGraphParameter("input", mapping, recipe, false),
            ],
            cancellationToken);
    }

    private static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        if (inputs is not null)
        {
            // WHY: Bind each supplied staged-input parameter in its original order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var parameterIndex = 0; parameterIndex < inputs.Count; parameterIndex++)
            {
                var parameter = inputs[parameterIndex];
                command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
            }
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<(long Sequence, long Child)>> ReadPairsAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        List<(long, long)> result = [];

        while (await native.ReadAsync(cancellationToken))
        {
            result.Add((native.GetInt64(0), native.GetInt64(1)));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    private static async Task<List<(long Sequence, string Value)>> ReadInputsAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        List<(long, string)> result = [];

        while (await native.ReadAsync(cancellationToken))
        {
            result.Add((native.GetInt64(0), native.GetString(1)));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    private static async Task<List<PlanRow>> ReadPlanAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        var table = native.GetOrdinal("table");
        var access = native.GetOrdinal("type");
        var key = native.GetOrdinal("key");
        var extra = native.GetOrdinal("Extra");
        List<PlanRow> result = [];

        while (await native.ReadAsync(cancellationToken))
        {
            result.Add(
                new PlanRow(
                    native.IsDBNull(table)
                        ? null
                        : native.GetString(table),
                    native.IsDBNull(access)
                        ? null
                        : native.GetString(access),
                    native.IsDBNull(key)
                        ? null
                        : native.GetString(key),
                    native.IsDBNull(extra)
                        ? null
                        : native.GetString(extra)));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record PlanRow(
        string? Table,
        string? Access,
        string? Key,
        string? Extra
    );
}
