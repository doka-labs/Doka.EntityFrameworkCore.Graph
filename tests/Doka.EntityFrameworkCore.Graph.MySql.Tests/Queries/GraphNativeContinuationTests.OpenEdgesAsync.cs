namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks each physical original once, including filtered early addresses and exact-budget EOF.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task OpenEdgesAsync_NativePhysicalPages_FollowDatabaseOrderWithoutLosingFilteredOrConvertedOriginals(
        string target,
        string profile,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        if (profile == "native-guid"
            && !native.IsMariaDb)
        {
            GraphNativeUuidFixture.AssertUnsupported(native, model => Configure(model, profile, true));

            return;
        }

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, profile, native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, profile, count, false, cancellationToken);
        await using var context = CreateContext(database, profile);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var expected = await StoredOrderAsync(context, profile, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = count,
                MaxRetainedSearchStates = 10000,
            },
            cancellationToken);

        var request = Request(context);
        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        await source.InspectNodeAsync(1, execution, cancellationToken);
        List<long> values = [];
        List<int> sizes = [];
        var eof = false;
        using var observation = database.Probe.Observe();
        execution.Retain(1);

        // Act
        await using (var cursor = await source.OpenEdgesAsync(
            1,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken))
        {
            for (var page = 0; page < 10; page++)
            {
                using var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                sizes.Add(batch.Count);

                for (var index = 0; index < batch.Count; index++)
                {
                    values.Add(batch[index].EdgeKey);
                }
            }
        }

        execution.Release(1);
        var commands = database.Probe.Commands;
        var seekCommand = commands.FirstOrDefault(command
            => command.Parameters.Any(parameter => parameter.Name.TrimStart('@') == "seek_l0"));

        var plan = seekCommand is null
            ? null
            : await ExplainAsync(context, seekCommand, cancellationToken);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.True(eof);
        Assert.Equal(expected, values);
        Assert.Equal(
            Enumerable
                .Range(1, count)
                .Select(value => (long)value),
            values.Order());

        Assert.Equal(
            count,
            values
                .Distinct()
                .Count());

        Assert.Equal(count, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.All(sizes, size => Assert.InRange(size, 1, 128));
        Assert.True(sizes.Count >= 3);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (profile == "native-guid")
        {
            // WHY: UUIDv1's native storage order differs from the CLR's low-field-first GUID comparison.
            Assert.NotEqual(
                Enumerable
                    .Range(1, count)
                    .Select(value => (long)value)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                expected);
        }

        if (profile == "converted")
        {
            Assert.Null(seekCommand);
            Assert.Contains(commands, command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.NotNull(seekCommand);
            Assert.DoesNotContain(
                commands,
                command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));

            Assert.NotNull(plan);
            Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
            _output.WriteLine(profile + " direct native plan: " + JsonSerializer.Serialize(plan));
        }
    }
}
