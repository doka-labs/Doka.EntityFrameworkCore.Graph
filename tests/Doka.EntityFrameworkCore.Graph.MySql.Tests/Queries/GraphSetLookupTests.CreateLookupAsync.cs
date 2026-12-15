namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetLookupTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks exact native index tuples, EXPLAIN eligibility and full-value fallback storage.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="domain">The complete mapped coordinate domain.</param>
    /// <param name="installed">Whether result roles are migration-managed installed tables.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CreateLookupAsync_ResultLookupInventoryAndNativePlan_PreserveCompleteCoordinateDomains(
        string target,
        string domain,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var graph = domain switch
        {
            "long" => typeof(NativeDirectedGraph),
            "guid" => typeof(NativeJoinedGraph),
            "composite" => typeof(NativeCompositeGraph),
            _ => typeof(GraphTemporaryWorksetTests.WorkspaceGraph),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => { Configure(model, domain, installed); },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, graph);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        GraphInstanceKey graphKey = domain == "composite"
            ? GraphInstanceKey.Of(new NativeScopeKey(1, 7))
            : GraphInstanceKey.Of(7L);

        await using var tables = new MySqlGraphSetTable(session, graphKey);
        var reference = domain is "wide" or "unbounded";
        string[] tuple = true switch
        {
            _ when domain == "composite" => ["K0", "K1"],
            _ when reference => ["O0", "K0"],
            _ => ["K0"],
        };

        var values = Values(domain);
        using var observation = database.Probe.Observe();

        // Act
        var address = await tables.CreateLookupAsync([tuple], cancellationToken);
        await tables.AppendAsync(address, tuple, values, cancellationToken);
        var indexes = await RowsAsync(context, $$"""SHOW INDEX FROM {{address}}""", [], cancellationToken);
        var parameters = tables
            .ReadParameters(address, cancellationToken)
            .ToList();

        List<string> predicate = [];

        for (var index = 0; index < tuple.Length; index++)
        {
            var name = "probe" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    tables.Metadata.FindProperty(tuple[index])!.GetRelationalTypeMapping(),
                    values[0][index],
                    false));

            predicate.Add($$"""`lookup`.{{tables.Quote(tuple[index])}} = @{{name}}""");
        }

        var select = $$"""
            SELECT `Sequence` FROM ({{tables.RelationSql(address)}}) AS `lookup`
            WHERE {{string.Join(" AND ", predicate)}}
            """;

        var plan = await RowsAsync(
            context,
            $$"""
            {{MySqlExplainFacts.TraditionalPrefix(context)}}{{select}}
            """,
            parameters,
            cancellationToken);

        var matching = await RowsAsync(context, select, parameters, cancellationToken);
        var distinct = await RowsAsync(
            context,
            $$"""
            SELECT COUNT(*) AS `Count` FROM (SELECT {{string.Join(", ", tuple.Select(tables.Quote))}}
            FROM ({{tables.RelationSql(address)}}) AS `stored`
            GROUP BY {{string.Join(", ", tuple.Select(tables.Quote))}}) AS `distinctKeys`
            """,
            tables.ReadParameters(address, cancellationToken),
            cancellationToken);

        var echo = reference
            ? await RowsAsync(
                context,
                $$"""
                SELECT HEX(`O0`) AS `Origin`,HEX(`K0`) AS `Key`
                FROM ({{tables.RelationSql(address)}}) AS `stored` ORDER BY `Sequence`
                """,
                tables.ReadParameters(address, cancellationToken),
                cancellationToken)
            : [];

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        // WHY: Release owned set-lookup tables before checking the final native-command and retained-resource
        // results.
        // ReSharper disable once DisposeOnUsingVariable
        await tables.DisposeAsync();

        // Assert
        if (!installed
            && domain == "wide")
        {
            // WHY: Both projected keys have one physical width. Their combined index still has
            // to account for both components and must fall back when it exceeds the key budget.
            Assert.Single(
                database.Probe.Commands,
                command => command.Sql.StartsWith(
                    "SELECT cs.MAXLEN FROM information_schema.COLUMNS",
                    StringComparison.Ordinal));
        }

        var lookups = indexes
            .Where(row => !Equals(row["Key_name"], "PRIMARY"))
            .ToArray();

        if (reference)
        {
            Assert.DoesNotContain(lookups, row => Equals(row["Column_name"], "O0"));
            Assert.Equal(
                values.Length,
                Convert.ToInt32(
                    Assert
                        .Single(distinct)["Count"],
                    CultureInfo.InvariantCulture));

            Assert.Equal(
                values.Select(row => Convert.ToHexString(Encoding.UTF8.GetBytes((string)row[0]!))),
                echo.Select(row => (string)row["Origin"]!));

            Assert.Equal(
                values.Select(row => Convert.ToHexString(Encoding.UTF8.GetBytes((string)row[1]!))),
                echo.Select(row => (string)row["Key"]!));

            if (!installed)
            {
                Assert.Contains("unindexed reference lookup: O0,K0", Assert.Single(creates), StringComparison.Ordinal);
            }
        }
        else
        {
            var lookup = lookups
                .GroupBy(row => (string)row["Key_name"]!)
                .Single(group => group
                    .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                    .Select(row => (string)row["Column_name"]!)
                    .SequenceEqual(tuple));

            Assert.All(
                lookup,
                row =>
                {
                    Assert.Equal(1, Convert.ToInt32(row["Non_unique"], CultureInfo.InvariantCulture));
                    Assert.Null(row["Sub_part"]);
                    Assert.Equal("BTREE", row["Index_type"]);
                });

            Assert.Contains(
                plan,
                row => Convert
                    .ToString(row["possible_keys"], CultureInfo.InvariantCulture)
                    ?.Split(',')
                    .Contains(lookup.Key, StringComparer.Ordinal) is true);

            Assert.Contains(plan, row => Equals(row["key"], lookup.Key) && row["type"] is "ref" or "eq_ref" or "const");

            if (installed)
            {
                var declared = lookups
                    .GroupBy(row => (string)row["Key_name"]!)
                    .ToArray();

                var endpoints = tuple
                    .Select(column => "S" + column[1..])
                    .Concat(tuple.Select(column => "T" + column[1..]))
                    .Append("Kind")
                    .ToArray();

                Assert.Equal(3, declared.Length);
                Assert.DoesNotContain(
                    declared,
                    index => index
                        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                        .Select(row => (string)row["Column_name"]!)
                        .SequenceEqual(endpoints));

                Assert.Contains(
                    declared,
                    index => index
                        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                        .Select(row => (string)row["Column_name"]!)
                        .Take(endpoints.Length)
                        .SequenceEqual(endpoints));
            }
        }

        Assert.Single(matching);
        Assert.Equal(
            installed
                ? 0
                : 1,
            creates.Length);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("ALTER TABLE", StringComparison.Ordinal)
                || command.Sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
