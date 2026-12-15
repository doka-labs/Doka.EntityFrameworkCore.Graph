namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Uses the original sealed range prefix for complete point matches, including empty ranges.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_PointGroupPrefix_ReplaysOriginalNativeInputForEmptyAndPopulatedRanges(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new PrefixCodec();
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePrefixKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixGraphs` (`Id`) VALUES (7), (8)",
                cancellationToken);

            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (102, 8, 2, 'outside')",
                cancellationToken);

            if (!empty)
            {
                await seed.Database.ExecuteSqlRawAsync(
                    "INSERT INTO `PrefixNodes` (`StorageId`, `Scope`, `Id`, `Payload`) VALUES (101, 7, 1, 'inside')",
                    cancellationToken);
            }
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(PrefixNode))
            ?? throw new InvalidOperationException("The actual automatic-index prefix source is absent.");

        var payload = Property(metadata, nameof(PrefixNode.Payload));
        List<string> actual = [];
        bool[] matches = [];
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(PrefixNode.Scope))] = new PrefixKey(7),
                },
                cancellationToken);

            using var selected = await range.ReadGroupsAsync(
                [payload],
                [
                    new MySqlGraphPhysicalSource.PointGroup(new object?[] { 101L }),
                    new MySqlGraphPhysicalSource.PointGroup(new object?[] { 102L }),
                ],
                cancellationToken);

            if (selected is not null)
            {
                for (var row = 0; row < selected.Count; row++)
                {
                    actual.Add((string)selected.Value(row, payload)!);
                }

                matches = [selected.Matches(0, 0), selected.Matches(0, 1)];
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // Assert
        Assert.Null(failure);
        Assert.Equal(
            empty
                ? []
                : s_expectedStringInside,
            actual);

        Assert.Equal(
            empty
                ? []
                : s_expectedBoolTrueFalse,
            matches);

        Assert.Equal(1, codec.Encoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("FROM `PrefixNodes`", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(2, physical.Length);
        Assert.Single(physical, command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));
        Assert.All(
            physical,
            command =>
            {
                var prefix = Assert.Single(command.Parameters, parameter => parameter.Name == "@guard0");
                Assert.Equal(7L, Convert.ToInt64(prefix.Value, CultureInfo.InvariantCulture));
                Assert.Equal(0, command.OpenReadersAtStart);
            });

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Prevents authentic raw scalar lineage from becoming permission for another mapped column.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_ObservedRawOperand_CannotReplaceAnotherActualPrimaryKeyProperty(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(true);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`) VALUES ('alpha', 101, 'one')",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        codec.Reset();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);
            using var first = await cursor.ReadAsync(1, cancellationToken)
                ?? throw new InvalidOperationException("The genuine native first row is absent.");

            var raw = first.ReadProviderOperand(0, payload);
            using var selected = await range.ReadGroupsAsync(
                [payload],
                [new MySqlGraphPhysicalSource.PointGroup(new object?[] { raw, new ConvertedPhysicalKey(101) })],
                cancellationToken);
        });

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The raw alias was accepted."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, codec.Encoded);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
