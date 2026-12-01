namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphBroadWorksetTests
{
    /// <summary>Preserves complete native identities, first sequences and operation-local cleanup.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether worksets use explicitly installed tables.</param>
    /// <param name="broadScope">Whether the graph scope also requires an operation-only physical key.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OpenAsync_NativeRowwiseAdmission_KeepsLongDistinctKeysAliasesAndSequenceOwnership(
        string target,
        bool installed,
        bool broadScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var sortLength = await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", cancellationToken);
        var values = Values(sortLength);
        var binding = GraphBinding.Create(
            context,
            broadScope
                ? typeof(BroadScopeGraph)
                : typeof(BroadNodeGraph));

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        GraphInstanceKey graph = broadScope
            ? GraphInstanceKey.Of(values.Graph)
            : GraphInstanceKey.Of(7L);

        GraphInstanceKey otherGraph = broadScope
            ? GraphInstanceKey.Of(values.OtherGraph)
            : GraphInstanceKey.Of(8L);

        using var observation = database.Probe.Observe();

        // Act
        await using var workset = await OpenAsync(session, graph, installed, cancellationToken);
        var native = (MySqlGraphWorkset<string>)workset;
        var primary = await PrimaryAsync(context, native.VisitedTable, cancellationToken);
        await workset.SeedAsync(values.Start, cancellationToken);
        var added = await workset.AddNextBatchAsync(
            new[]
            {
                values.StartAlias,
                values.Middle,
                values.Middle.ToUpperInvariant(),
                values.End,
                values.End,
            },
            cancellationToken);

        var initial = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);
        string[] frontier;
        long first;
        long last;

        using (var portion = await workset.ReadCurrentAsync(8, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            frontier = portion!.Nodes.ToArray();
            first = portion.FirstSequence;
            last = portion.LastSequence;
        }

        var eof = await workset.ReadCurrentAsync(8, cancellationToken);
        var cycle = await workset.AddNextBatchAsync(
            new[] { values.Start, values.Middle, values.End },
            cancellationToken);

        var complete = await workset.AdvanceAsync(cancellationToken);
        var stored = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""
            SELECT `Sequence`,HEX(`K0`) AS `Key`{{(broadScope
                ? ",HEX(`G0`) AS `Scope`"
                : "")}}
            FROM {{native.VisitedTable}}
            WHERE {{native.ScopePredicate()}}
            ORDER BY `Sequence`
            """,
            native.ScopeParameters(),
            cancellationToken);

        await using var foreign = installed
            ? await OpenAsync(session, otherGraph, true, cancellationToken)
            : null;

        string[] ownerPrimary = [];
        string[] ownerForeignKey = [];

        if (installed)
        {
            ownerPrimary = await PrimaryAsync(context, "`BroadOwner`", cancellationToken);
            ownerForeignKey = (await GraphSetLookupTests.RowsAsync(
                    context,
                    """
                    SELECT COLUMN_NAME AS `Column`
                    FROM information_schema.KEY_COLUMN_USAGE
                    WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='BroadVisited' AND
                    REFERENCED_TABLE_NAME='BroadOwner'
                    ORDER BY ORDINAL_POSITION
                    """,
                    [],
                    cancellationToken))
                .Select(row => (string)row["Column"]!)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            await foreign!.SeedAsync(values.Start, cancellationToken);
        }

        // WHY: Dispose the workset before querying installed rows to verify exactly its private ownership was cleaned
        // up.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();
        var afterOne = installed
            ? await ScalarAsync(
                context,
                "SELECT COUNT(*) AS `Value` FROM `BroadVisited`",
                cancellationToken)
            : 0;

        var foreignScope = installed && broadScope
            ? await GraphSetLookupTests.RowsAsync(
                context,
                "SELECT HEX(`G0`) AS `Scope` FROM `BroadOwner`",
                [],
                cancellationToken)
            : [];

        if (foreign is not null)
        {
            // WHY: Dispose the foreign workset before checking that only its independently owned installed rows are
            // removed.
            // ReSharper disable once DisposeOnUsingVariable
            await foreign.DisposeAsync();
        }

        var remaining = installed
            ? await RemainingAsync(context, cancellationToken)
            : 0;

        var commands = database.Probe.Commands;

        // Assert
        Assert.True(values.PrefixLength > sortLength);
        Assert.Equal(
            broadScope
                ? s_expectedStringOperationIdSequence
                : s_expectedStringOperationIdG0Sequence,
            primary);

        Assert.Equal(2, added);
        Assert.Equal(new[] { values.Start }, initial);
        Assert.True(advanced);
        Assert.Equal(new[] { values.Middle, values.End }, frontier);
        Assert.Equal(3, first);
        Assert.Equal(5, last);
        Assert.Null(eof);
        Assert.Equal(0, cycle);
        Assert.False(complete);
        Assert.Equal(
            new[] { values.Start, values.Middle, values.End }.Select(value =>
                Convert.ToHexString(Encoding.UTF8.GetBytes(value))),
            stored.Select(row => (string)row["Key"]!));

        Assert.Equal(
            new long[] { 1, 3, 5 },
            stored.Select(row =>
                Convert.ToInt64(row["Sequence"], CultureInfo.InvariantCulture)));

        Assert.Contains(
            commands,
            command => command.Sql.StartsWith(
                    "SELECT EXISTS (SELECT 1 FROM",
                    StringComparison.Ordinal)
                && command.Sql.Contains(") OR EXISTS (SELECT 1 FROM", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "ON DUPLICATE KEY UPDATE",
                StringComparison.Ordinal));

        if (installed)
        {
            var scope = broadScope
                ? new[] { "OperationId" }
                : new[] { "OperationId", "G0" };

            Assert.Equal(scope, ownerPrimary);
            Assert.Equal(scope, ownerForeignKey);
            Assert.Equal(1, afterOne);
            Assert.Equal(0, remaining);
            Assert.DoesNotContain(
                commands,
                command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(
                3,
                commands.Count(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)));

            Assert.Equal(
                3,
                commands.Count(command => command.Sql.StartsWith(
                    "DROP TEMPORARY TABLE",
                    StringComparison.Ordinal)));
        }

        if (broadScope)
        {
            var expected = Convert.ToHexString(Encoding.UTF8.GetBytes(values.Graph));
            Assert.All(stored, row => Assert.Equal(expected, row["Scope"]));

            if (installed)
            {
                Assert.Equal(
                    Convert.ToHexString(Encoding.UTF8.GetBytes(values.OtherGraph)),
                    Assert
                        .Single(foreignScope)["Scope"]);
            }
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
