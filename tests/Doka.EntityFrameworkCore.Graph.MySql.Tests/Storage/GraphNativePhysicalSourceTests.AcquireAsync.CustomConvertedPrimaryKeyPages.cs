namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Seeks actual native keys independently of the model decoder's roundtrip behavior.</summary>
    [Theory]
    [MemberData(nameof(ConvertedKeyCases))]
    public async Task AcquireAsync_CustomConvertedPrimaryKeyPages_RetainOriginalProviderSeekAtoms(
        string target,
        bool lossyDecoder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var codec = new ConvertedKeyCodec(lossyDecoder);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureConvertedKeys(model, codec),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalConvertedRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 101, 'one'), ('alpha', 102, 'two'), ('alpha', 103, 'three')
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
        var metadata = context.Model.FindEntityType(typeof(ConvertedPhysicalRow))
            ?? throw new InvalidOperationException("The actual converted physical table is absent.");

        var key = Property(metadata, nameof(ConvertedPhysicalRow.Id));
        var payload = Property(metadata, nameof(ConvertedPhysicalRow.Payload));
        List<long> decoded = [];
        List<string> payloads = [];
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
                    [Property(metadata, nameof(ConvertedPhysicalRow.Scope))] = "ALPHA",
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

                decoded.Add(((ConvertedPhysicalKey)page.Value(0, key)!).Value);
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
        Assert.Equal(s_expectedStringOneTwoThree, payloads);
        Assert.Equal(
            lossyDecoder
                ? new long[] { 10, 10, 10 }
                : new long[] { 101, 102, 103 },
            decoded);

        Assert.Equal(0, codec.Encoded);
        Assert.Equal(3, codec.Decoded);
        var physical = database
            .Probe
            .Commands
            .Where(command => command.Sql.Contains("FROM `PhysicalConvertedRows`", StringComparison.Ordinal))
            .ToArray();

        Assert.DoesNotContain("LIMIT", physical[0].Sql, StringComparison.Ordinal);
        var maximumReads = physical
            .Where(command => IsMaximum(command.Sql))
            .ToArray();

        var payloadReads = physical
            .Where(command => IsPayload(command.Sql))
            .ToArray();

        Assert.Equal(4, maximumReads.Length);
        Assert.Equal(3, payloadReads.Length);
        long[] nativePositions = [101, 102, 103];
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is long)
                .Select(parameter => (long)parameter.Value!));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is long)
                .Select(parameter => (long)parameter.Value!));

        Assert.All(
            payloadReads,
            command => Assert.Contains(
                command.Parameters,
                parameter => parameter.Name.StartsWith("@upper", StringComparison.Ordinal)
                    && Equals(parameter.Value, nativePositions[^1])));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps complete native character keys before the mapped char customizer discards UTF16 units.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AcquireAsync_NativeCharacterPrimaryKey_SeekRetainsCompleteSupplementaryScalarStrings(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureCharacterKeys,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `PhysicalCharacterRows` (`Scope`, `Id`, `Payload`)
                VALUES ('alpha', 'A', 'letter'), ('alpha', CONVERT(X'F09F9880' USING utf8mb4), 'face'),
                ('alpha', CONVERT(X'F09F9881' USING utf8mb4), 'grin')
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
        var metadata = context.Model.FindEntityType(typeof(CharacterPhysicalRow))
            ?? throw new InvalidOperationException("The actual native character table is absent.");

        var key = Property(metadata, nameof(CharacterPhysicalRow.Id));
        var payload = Property(metadata, nameof(CharacterPhysicalRow.Payload));
        List<char> decoded = [];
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
                    [Property(metadata, nameof(CharacterPhysicalRow.Scope))] = "ALPHA",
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

                decoded.Add((char)page.Value(0, key)!);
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
        Assert.Equal(s_expectedStringLetterFaceGrin, payloads);
        Assert.Equal(s_expectedCharAud83Dud83D, decoded);
        var physical = database.Probe.Commands.Where(command => command.Sql.Contains(
            "FROM `PhysicalCharacterRows`",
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
        var nativePositions = new[] { "A", "\U0001F600", "\U0001F601" };
        Assert.Equal(
            nativePositions,
            maximumReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is string text
                    && text != "alpha")
                .Select(parameter => Assert.IsType<string>(parameter.Value)));

        Assert.Equal(
            nativePositions.Take(2),
            payloadReads
                .SelectMany(command => command.Parameters)
                .Where(parameter => parameter.Name.StartsWith("@after", StringComparison.Ordinal)
                    && parameter.Value is string text
                    && text != "alpha")
                .Select(parameter => Assert.IsType<string>(parameter.Value)));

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
}
