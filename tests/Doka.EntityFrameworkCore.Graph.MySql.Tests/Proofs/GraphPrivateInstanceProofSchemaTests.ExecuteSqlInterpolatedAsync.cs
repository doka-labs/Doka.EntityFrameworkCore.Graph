namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    [Theory]
    [MemberData(nameof(FiniteDomainCases))]
    public async Task
        ExecuteSqlInterpolatedAsync_ClosedNative_UnionCandidateExposesCaseAndSetOrderLossAgainstOrdinarySources(
            string target,
            string profile,
            string first,
            string second,
            string candidate,
            string left,
            string right
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureRange<string>(model, first, second, candidate, globalProof: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `RangeA` (`Id`) VALUES ({left})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `RangeB` (`Id`) VALUES ({right})",
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `RangeNodes` (`Id`, `Kind`, `GraphId`) SELECT {1L}, {0}, `Id` FROM `RangeA`
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `RangeNodes` (`Id`, `Kind`, `GraphId`) SELECT {2L}, {1}, `Id` FROM `RangeB`
            """,
            cancellationToken);

        await using var query = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        query.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        query.CommandText = "SELECT `Id` FROM `RangeA`";
        var firstSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `Id` FROM `RangeB`";
        var secondSource = await query.ExecuteScalarAsync(cancellationToken);
        query.CommandText = "SELECT `GraphId` FROM `RangeNodes` ORDER BY `Id`";
        await using var candidateReader = await query.ExecuteReaderAsync(cancellationToken);
        List<string> values = [];

        while (await candidateReader.ReadAsync(cancellationToken))
        {
            values.Add(candidateReader.GetString(0));
        }

        // WHY: Close candidateReader before reusing the same native command/connection for query.CommandText = """;
        // delaying closure to lexical scope exit would leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        await candidateReader.DisposeAsync();
        query.CommandText = """
        SELECT (SELECT a.`Id` = b.`Id` FROM `RangeA` a CROSS
        JOIN `RangeB` b), (SELECT a.`GraphId` = b.`GraphId` FROM `RangeNodes` a CROSS JOIN `RangeNodes` b
        WHERE a.`Id` = 1 AND b.`Id` = 2)
        """;

        await using var comparison = await query.ExecuteReaderAsync(cancellationToken);
        await comparison.ReadAsync(cancellationToken);
        var sourceEquality = comparison.GetBoolean(0);
        var candidateEquality = comparison.GetBoolean(1);
        _output.WriteLine(
            "Profile={0}; Sources=[{1}],[{2}]; Candidate=[{3}]; Equality={4}/{5}",
            profile,
            firstSource ?? "(null)",
            secondSource ?? "(null)",
            string.Join("]/[", values),
            sourceEquality,
            candidateEquality);

        // Assert
        Assert.Equal(2, values.Count);
        Assert.Equal(profile is not "set-reordered", sourceEquality == candidateEquality);
        var fullValuesPreserved = StringComparer.Ordinal.Equals(firstSource as string, values[0])
            && StringComparer.Ordinal.Equals(secondSource as string, values[1]);

        Assert.Equal(profile is not ("enum-alias" or "set-reordered"), fullValuesPreserved);
        Assert.DoesNotContain(context.Model.GetEntityTypes(), entity => entity.GetTableName() == "RangeProofs");
    }

    [Theory]
    [MemberData(nameof(DomainCases))]
    public async Task ExecuteSqlInterpolatedAsync_GlobalDdl_PreservesCompleteInstanceBranchesAndRejectsInvalidTuples(
        string target,
        string variant,
        byte kind,
        byte flavor,
        int expectedError
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureDomain(model, variant),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `FamilyProofs` (`GraphAddress0`, `GraphAddress1`, `GraphAddress2`, `PrivateVersion`)
                VALUES ({kind}, {flavor}, {7L}, {Guid.Empty})
                """,
                TestContext.Current.CancellationToken));

        var count = await context
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM `FamilyProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertError(failure, expectedError);
        Assert.Equal(
            expectedError == 0
                ? 1
                : 0,
            count);

        Assert.Contains(
            database.SchemaCommands,
            command => command.Sql.Contains(
                "CREATE TABLE `FamilyProofs`",
                StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(LocalCases))]
    public async Task ExecuteSqlInterpolatedAsync_SourceLocalProof_PreservesItsOwnLiteralAndPhysicalForeignKey(
        string target,
        byte kind,
        long owner,
        int expectedError
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureDomain(model, "branches"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO `FamilyA` (`Id`, `Flavor`) VALUES ({7L}, {0})",
            TestContext.Current.CancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO `LocalAProofs` (`GraphAddress0`, `GraphAddress1`, `GraphAddress2`, `PrivateVersion`)
                VALUES ({kind}, {0}, {owner}, {Guid.Empty})
                """,
                TestContext.Current.CancellationToken));

        var count = await context
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM `LocalAProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        AssertError(failure, expectedError);
        Assert.Equal(
            expectedError == 0
                ? 1
                : 0,
            count);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteSqlInterpolatedAsync_FixedInstanceProofs_RetainTheOriginalScalarMapping(
        string target
    )
    {
        // Arrange
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                model
                    .Entity<FixedNode>()
                    .ToTable("FixedNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model.HasGraph<FixedGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .FixedInstance(7L);

                    graph.Nodes<FixedNode>(source => source.HasNodeKey(row => row.Id));
                    graph.PrivateInstanceProofs(proof => proof
                        .Version()
                        .ToTable("FixedProofs"));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var context = database.CreateContext();

        // Act
        var changed = await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO `FixedProofs` (`GraphAddress0`, `PrivateVersion`) VALUES ({7L}, {Guid.Empty})
            """,
            TestContext.Current.CancellationToken);

        var address = await context
            .Database
            .SqlQuery<long>(
                $"SELECT `GraphAddress0` AS Value FROM `FixedProofs`")
            .SingleAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(7L, address);
        Assert.Contains(
            database.SchemaCommands,
            command => command.Sql.Contains(
                "`GraphAddress0` bigint",
                StringComparison.OrdinalIgnoreCase));
    }
}
