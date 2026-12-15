namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves a fitting Host key through an exact sequence-keyed temporary workspace.</summary>
    /// <param name="target">The selected native database target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_FittingFullHostUtf8Key_UsesSequenceIdentityWhenCompleteHelperPkExceedsBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureWideUtf8,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fullKey = new string('x', 765);
        var suffixKey = new string('x', 764) + "y";
        var caseKey = fullKey.ToUpperInvariant();

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            await seed.SaveChangesAsync(cancellationToken);

            // WHY: The Host tracker folds binary-distinct spellings; native parameters preserve this control.
            await seed.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `WorkspaceNodes` (`StorageId`,`GraphId`,`Id`)
                VALUES ({1},{7L},{fullKey}),({2},{7L},{suffixKey}),({3},{7L},{caseKey})
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<WorkspaceGraph>()
            .InGraph(7)
            .Structural();

        var stored = await scope.ContainsNodeAsync(fullKey, cancellationToken);
        var nativeLength = await ScalarAsync(
            context,
            """
            SELECT CHARACTER_MAXIMUM_LENGTH FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND COLUMN_NAME='Id'
            """,
            cancellationToken);

        var nativeCharset = await ScalarAsync(
            context,
            """
            SELECT CHARACTER_SET_NAME FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND COLUMN_NAME='Id'
            """,
            cancellationToken);

        var fullIdentityIndexes = await ScalarAsync(
            context,
            """
            SELECT COUNT(*) FROM (SELECT INDEX_NAME FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND NON_UNIQUE=0
            GROUP BY INDEX_NAME HAVING GROUP_CONCAT(COLUMN_NAME
            ORDER BY SEQ_IN_INDEX)='GraphId,Id' AND SUM(SUB_PART IS NOT NULL)=0) AS full_identity
            """,
            cancellationToken);

        var nativePrefixes = await ScalarAsync(
            context,
            """
            SELECT COUNT(*) FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='WorkspaceNodes' AND INDEX_NAME<>'PRIMARY' AND
            COLUMN_NAME='Id' AND SUB_PART IS NOT NULL
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(scope.Binding, execution, true, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await using var workset = await MySqlGraphTemporaryWorkset<string>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        var native = (MySqlGraphWorkset<string>)workset;
        var indexes = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""SHOW INDEX FROM {{native.VisitedTable}}""",
            [],
            cancellationToken);

        await workset.SeedAsync(fullKey, cancellationToken);
        var added = await workset.AddNextBatchAsync(
            new[] { fullKey, suffixKey, caseKey, suffixKey },
            cancellationToken);

        var initial = await DrainAsync(workset, 2, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);
        var reached = await DrainAsync(workset, 2, cancellationToken);
        var repeated = await workset.AddNextBatchAsync(new[] { fullKey, suffixKey, caseKey }, cancellationToken);
        var rows = await GraphSetLookupTests.RowsAsync(
            context,
            $$"""
            SELECT HEX(`K0`) AS `Key`,CHAR_LENGTH(`K0`) AS `Length` FROM {{native.VisitedTable}}
            WHERE {{native.ScopePredicate()}} ORDER BY `Sequence`
            """,
            native.ScopeParameters(),
            cancellationToken);

        // WHY: Dispose the populated workset before recording cleanup SQL and checking installed/temporary state
        // removal.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();
        var commands = database.Probe.Commands;

        // Assert
        Assert.True(stored);
        Assert.Equal(16384, database.ServerFacts.InnoDbPageSize);
        Assert.Equal(765, Convert.ToInt32(nativeLength, CultureInfo.InvariantCulture));
        Assert.Equal("utf8mb4", Assert.IsType<string>(nativeCharset));
        Assert.True(Convert.ToInt32(fullIdentityIndexes, CultureInfo.InvariantCulture) > 0);
        Assert.Equal(0, Convert.ToInt32(nativePrefixes, CultureInfo.InvariantCulture));
        Assert.True(765L * 4 + sizeof(long) <= 3072);
        Assert.True(765L * 4 + sizeof(long) + 16 > 3072);
        Assert.Equal(
            s_expectedStringOperationIdG0Sequence,
            indexes
                .Where(row => Equals(row["Key_name"], "PRIMARY"))
                .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                .Select(row => (string)row["Column_name"]!));

        Assert.All(indexes, row => Assert.Null(row["Sub_part"]));
        Assert.DoesNotContain(indexes, row => Equals(row["Column_name"], "K0"));
        Assert.Equal(2, added);
        Assert.Equal(new[] { fullKey }, initial);
        Assert.True(advanced);
        Assert.Equal(new[] { suffixKey, caseKey }, reached);
        Assert.Equal(0, repeated);
        Assert.Equal(
            new[] { fullKey, suffixKey, caseKey }.Select(value => Convert.ToHexString(Encoding.UTF8.GetBytes(value))),
            rows.Select(row => (string)row["Key"]!));

        Assert.All(rows, row => Assert.Equal(765, Convert.ToInt32(row["Length"], CultureInfo.InvariantCulture)));
        var creates = commands
            .Where(command => command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(3, creates.Length);
        Assert.All(creates, command => Assert.Contains("`K0` varchar(765)", command.Sql, StringComparison.Ordinal));
        Assert.Equal(
            3,
            commands.Count(command => command.Sql.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal)));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("ON DUPLICATE KEY UPDATE", StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
