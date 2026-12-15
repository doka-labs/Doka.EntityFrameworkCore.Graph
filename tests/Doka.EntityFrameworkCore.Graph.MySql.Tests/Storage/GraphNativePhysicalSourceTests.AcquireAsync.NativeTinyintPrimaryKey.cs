namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps native numeric PK identity before the driver's tinyint Boolean normalization.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_NativeTinyintPrimaryKey_SeekRetainsDistinctNoncanonicalBooleanNumbers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTinyKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalTinyRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 0, 'zero'), ('alpha', 2, 'two'), ('alpha', 3, 'three')
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = context.Model.FindEntityType(typeof(TinyPhysicalRow))
            ?? throw new InvalidOperationException("The actual native tinyint table is absent.");

        var key = Property(metadata, nameof(TinyPhysicalRow.Id));
        var payload = Property(metadata, nameof(TinyPhysicalRow.Payload));
        List<bool> decoded = [];
        List<string> payloads = [];
        var ended = false;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var range = await MySqlGraphPhysicalSource.AcquireAsync(
                frame,
                metadata,
                new Dictionary<IProperty, object?>
                {
                    [Property(metadata, nameof(TinyPhysicalRow.Scope))] = "ALPHA",
                },
                cancellationToken);

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 4; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                decoded.Add((bool)page.Value(0, key)!);
                payloads.Add((string)page.Value(0, payload)!);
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
        Assert.True(ended);
        Assert.Equal(s_expectedStringZeroTwoThree, payloads);
        Assert.Equal(s_expectedBoolFalseTrueTrue, decoded);
        var physical = database.Probe.Commands.Where(command => command.Sql.Contains(
            "FROM `PhysicalTinyRows`",
            StringComparison.Ordinal));

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        // WHY: The captured command snapshot is repeatable; maximum and payload reads need separate assertions.
        // ReSharper disable once PossibleMultipleEnumeration
        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(4, maximumReads.Length);
        Assert.Equal(3, payloadReads.Length);
        long[] nativePositions = [0, 2, 3];
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is not string)
                .Select(parameter => Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture)));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is not string)
                .Select(parameter => Convert.ToInt64(parameter.Value, CultureInfo.InvariantCulture)));

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                command.Parameters,
                parameter => parameter.Name.StartsWith("@upper", StringComparison.Ordinal)
                    && Equals(parameter.Value, nativePositions[^1])));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Replays the actual original native scope even when a Host encoder changes later.</summary>
    [Theory]
    [MemberData(nameof(RangeCases))]
    public async Task AcquireAsync_AcquiredPrefix_ReplaysOnceConvertedNativeInputForEmptyAndPopulatedRanges(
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
        var ended = false;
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

            using var cursor = range.OpenCursor([payload]);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var page = await cursor.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                actual.Add((string)page.Value(0, payload)!);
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
        Assert.True(ended);
        Assert.Equal(
            empty
                ? []
                : s_expectedStringInside,
            actual);

        Assert.Equal(1, codec.Encoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("FROM `PrefixNodes`", StringComparison.Ordinal))
            .ToArray();

        Assert.True(physical.Length >= 2);
        Assert.All(
            physical,
            command =>
            {
                var prefix = Assert.Single(command.Parameters, parameter => parameter.Name == "@guard0");
                Assert.Equal(7L, Convert.ToInt64(prefix.Value, CultureInfo.InvariantCulture));
            });

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rejects invalid finite point shapes before any native point result can be published.</summary>
    [Theory]
    [MemberData(nameof(PointBoundCases))]
    public async Task AcquireAsync_PointGroupShapeAndMaskBounds_FailBeforeNativeMatchRead(
        string target,
        bool incompleteTuple
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await OpenAsync(context, execution, boundary, cancellationToken);
        var metadata = Metadata(context);
        var groups = incompleteTuple
            ? new[] { new MySqlGraphPhysicalSource.PointGroup(new object?[] { "alpha", 1, new byte[] { 1 } }) }
            : Enumerable
                .Range(0, 65)
                .Select(_ => new MySqlGraphPhysicalSource.PointGroup(Point("alpha", 1, 1)))
                .ToArray();

        Exception? failure;
        NativeCommandObservation[] commands;

        // Act
        using (var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            metadata,
            new Dictionary<IProperty, object?> { [Property(metadata, nameof(PhysicalRow.Scope))] = "alpha" },
            cancellationToken))
        using (database.Probe.Observe())
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var page = await range.ReadGroupsAsync(
                    [Property(metadata, nameof(PhysicalRow.Code))],
                    groups,
                    cancellationToken);
            });

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            commands = database.Probe.Commands.ToArray();
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The invalid point set succeeded."),
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(commands, command => command.Sql.Contains("__doka_matches", StringComparison.Ordinal));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
    }
}
