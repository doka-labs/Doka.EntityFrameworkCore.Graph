namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAsOfTests
{
    /// <summary>Gets the direct interval and converted presence cases for each selected target.</summary>
    public static TheoryData<string, bool> LookupCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Qualifies every consumed native lookup and checks when node staging is unnecessary.</summary>
    /// <param name="target">The selected native database target.</param>
    /// <param name="converted">Whether the presence mapping requires the projection path.</param>
    [Theory]
    [MemberData(nameof(LookupCases))]
    public async Task InitializeAsync_TemporalAdmissionIndexesIts_CompleteConsumedNodeAndEdgeCoordinates(
        string target,
        bool converted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);

                if (converted)
                {
                    // WHY: An opaque converter prevents the direct predicate from assuming native
                    // presence semantics. Keep identical input and therefore the same admitted nodes.
                    model
                        .Entity<Node>()
                        .Property(node => node.Present)
                        .HasConversion(
                            value => value,
                            value => value);
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var request = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .AsOf(new DateTimeOffset(s_start))
            .CaptureReadRequest();

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 10000 }, cancellationToken);

        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        using var observation = database.Probe.Observe();

        // Act
        await source.InitializeAsync(execution, cancellationToken);
        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Direct`", StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        List<List<Dictionary<string, object?>>> catalogs = [];
        List<List<Dictionary<string, object?>>> plans = [];

        for (var index = 0; index < creates.Length; index++)
        {
            var address = Regex
                .Match(
                    creates[index],
                    "^CREATE TEMPORARY TABLE (`[^`]+`)",
                    RegexOptions.CultureInvariant)
                .Groups[1].Value;

            var coordinate = converted && index == 0
                ? "K0"
                : "E0";

            catalogs.Add(
                await GraphSetLookupTests.RowsAsync(
                    context,
                    $$"""
                    SHOW INDEX
                    FROM {{address}}
                    """,
                    [],
                    cancellationToken));

            plans.Add(
                await GraphSetLookupTests.RowsAsync(
                    context,
                    $$"""
                    {{MySqlExplainFacts.TraditionalPrefix(context)}}SELECT `Sequence`
                    FROM {{address}}
                    WHERE `{{coordinate}}` = 1
                    """,
                    [],
                    cancellationToken));
        }

        // WHY: Release source-owned availability worksets before asserting zero retained state and closed native
        // readers.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.Equal(
            converted
                ? 2
                : 1,
            creates.Length);

        if (!converted)
        {
            Assert.Contains(
                database.Probe.Commands,
                command =>
                    command.Sql.Contains("EXISTS", StringComparison.Ordinal)
                    && command.Sql.Contains("AsOfNodes", StringComparison.Ordinal)
                    && command.Sql.Contains("Present", StringComparison.Ordinal));
        }

        for (var index = 0; index < catalogs.Count; index++)
        {
            var coordinate = converted && index == 0
                ? "K0"
                : "E0";

            var lookup = Assert.Single(catalogs[index], row => Equals(row["Key_name"], "DokaLookup0"));
            Assert.Equal(coordinate, lookup["Column_name"]);
            Assert.Equal(1, Convert.ToInt32(lookup["Seq_in_index"], CultureInfo.InvariantCulture));
            Assert.Equal(1, Convert.ToInt32(lookup["Non_unique"], CultureInfo.InvariantCulture));
            Assert.Null(lookup["Sub_part"]);
            Assert.Equal("BTREE", lookup["Index_type"]);
            Assert.Contains(
                plans[index],
                row => Convert
                    .ToString(row["possible_keys"], CultureInfo.InvariantCulture)
                    ?
                    .Split(',')
                    .Contains("DokaLookup0", StringComparer.Ordinal) is true);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "ALTER TABLE",
                    StringComparison.Ordinal)
                || command.Sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
